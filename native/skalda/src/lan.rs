//! Single-use invitation, one active peer. No discovery, no firewall changes.
use crate::sharing::{Event, Exchange, MAX};
use std::{
    io::{self, Read, Write},
    net::{Ipv4Addr, SocketAddr, TcpListener, TcpStream},
    sync::mpsc,
    thread,
    time::{Duration, Instant},
};
type Result<T> = std::result::Result<T, Box<dyn std::error::Error>>;
const PROTOCOL: &str = "Noise_NNpsk0_25519_ChaChaPoly_BLAKE2s";
fn push(stream: &mut TcpStream, data: &[u8]) -> Result<()> {
    stream.write_all(&u16::try_from(data.len())?.to_be_bytes())?;
    stream.write_all(data)?;
    Ok(())
}
fn pull(stream: &mut TcpStream) -> Result<Vec<u8>> {
    let mut size = [0; 2];
    stream.read_exact(&mut size)?;
    let mut data = vec![0; u16::from_be_bytes(size) as usize];
    stream.read_exact(&mut data)?;
    Ok(data)
}
struct Channel {
    stream: TcpStream,
    transport: snow::TransportState,
}
impl Channel {
    fn open(mut stream: TcpStream, key: &[u8; 32], host: bool) -> Result<Self> {
        stream.set_nonblocking(false)?;
        stream.set_nodelay(true)?;
        stream.set_read_timeout(Some(Duration::from_secs(5)))?;
        stream.set_write_timeout(Some(Duration::from_secs(5)))?;
        let builder = snow::Builder::new(PROTOCOL.parse()?).psk(0, key)?;
        let mut handshake = if host {
            builder.build_responder()?
        } else {
            builder.build_initiator()?
        };
        let mut buf = [0; 65535];
        for turn in 0..2 {
            if (turn == 0) == host {
                handshake.read_message(&pull(&mut stream)?, &mut buf)?;
            } else {
                let n = handshake.write_message(&[], &mut buf)?;
                push(&mut stream, &buf[..n])?;
            }
        }
        Ok(Self {
            stream,
            transport: handshake.into_transport_mode()?,
        })
    }
    fn send(&mut self, bytes: &[u8]) -> Result<()> {
        if bytes.len() > MAX {
            return Err("Слишком большой документ".into());
        }
        let mut buf = vec![0; 65535];
        let size = (bytes.len() as u32).to_be_bytes();
        for frame in std::iter::once(size.as_slice()).chain(bytes.chunks(60000)) {
            let n = self.transport.write_message(frame, &mut buf)?;
            push(&mut self.stream, &buf[..n])?;
        }
        Ok(())
    }
    fn receive(&mut self) -> Result<Vec<u8>> {
        let mut buf = vec![0; 65535];
        let n = self
            .transport
            .read_message(&pull(&mut self.stream)?, &mut buf)?;
        let size = u32::from_be_bytes(buf[..n].try_into()?) as usize;
        if size > MAX {
            return Err("Превышен размер документа".into());
        }
        let mut bytes = vec![0; size];
        for chunk in bytes.chunks_mut(60000) {
            let n = self
                .transport
                .read_message(&pull(&mut self.stream)?, &mut buf)?;
            if n != chunk.len() {
                return Err("Размер фрагмента не совпадает".into());
            }
            chunk.copy_from_slice(&buf[..n]);
        }
        Ok(bytes)
    }
}
fn local(ip: Ipv4Addr) -> bool {
    ip.is_private() || ip.is_loopback() || ip.is_link_local()
}
pub fn host(address: &str, initial: Vec<u8>) -> Result<(Exchange, String)> {
    let ip = address
        .trim()
        .parse::<Ipv4Addr>()
        .map_err(|_| "Укажите локальный IPv4 этого компьютера")?;
    if !local(ip) {
        return Err("Укажите частный адрес сети".into());
    }
    let socket = TcpListener::bind((ip, 0))?;
    socket.set_nonblocking(true)?;
    let mut key = [0; 32];
    getrandom::fill(&mut key).map_err(|_| "Не удалось создать приглашение")?;
    let endpoint = socket.local_addr()?;
    let invite = format!(
        "skalda3://{endpoint}/{}",
        key.iter().map(|b| format!("{b:02x}")).collect::<String>()
    );
    Ok((worker(Some(socket), endpoint, key, initial), invite))
}
pub fn join(invite: &str) -> Result<Exchange> {
    let (address, secret) = invite
        .trim()
        .strip_prefix("skalda3://")
        .and_then(|s| s.split_once('/'))
        .ok_or("Вставьте приглашение Skalda R3")?;
    let endpoint: SocketAddr = address.parse()?;
    if !matches!(endpoint.ip(),std::net::IpAddr::V4(ip) if local(ip))
        || secret.len() != 64
        || !secret.is_ascii()
    {
        return Err("Неверное приглашение".into());
    }
    let mut key = [0; 32];
    for (i, b) in key.iter_mut().enumerate() {
        *b = u8::from_str_radix(&secret[i * 2..i * 2 + 2], 16)?
    }
    Ok(worker(None, endpoint, key, vec![]))
}
fn worker(
    listener: Option<TcpListener>,
    endpoint: SocketAddr,
    key: [u8; 32],
    mut outgoing: Vec<u8>,
) -> Exchange {
    let (send, rx) = mpsc::channel();
    let (tx, recv) = mpsc::channel();
    let worker = thread::spawn(move || {
        let work = move |send: &mpsc::Sender<Event>| -> Result<()> {
            let host = listener.is_some();
            let mut saved = 0;
            let socket = if let Some(listener) = listener {
                let start = Instant::now();
                loop {
                    if start.elapsed() > Duration::from_secs(300) {
                        return Err("Приглашение истекло".into());
                    }
                    match listener.accept() {
                        Ok((stream, _)) => break stream,
                        Err(e) if e.kind() == io::ErrorKind::WouldBlock => {}
                        Err(e) => return Err(e.into()),
                    }
                    match recv.recv_timeout(Duration::from_millis(80)) {
                        Ok(bytes) => {
                            outgoing = bytes;
                            saved += 1
                        }
                        Err(mpsc::RecvTimeoutError::Disconnected) => return Ok(()),
                        Err(_) => {}
                    }
                }
            } else {
                TcpStream::connect_timeout(&endpoint, Duration::from_secs(6))?
            };
            let mut pipe = Channel::open(socket, &key, host)?;
            let mut first = true;
            loop {
                while let Ok(bytes) = recv.try_recv() {
                    outgoing = bytes;
                    saved += 1
                }
                if !host {
                    pipe.send(&outgoing)?;
                }
                let incoming = pipe.receive()?;
                if host {
                    pipe.send(&outgoing)?;
                }
                outgoing.clear();
                if !incoming.is_empty() && send.send(Event::Remote(incoming)).is_err() {
                    break;
                }
                if first {
                    if send.send(Event::Ready).is_err() {
                        break;
                    }
                    first = false
                }
                for _ in 0..saved {
                    if send.send(Event::Saved).is_err() {
                        return Ok(());
                    }
                }
                saved = 0;
                match recv.recv_timeout(Duration::from_millis(140)) {
                    Ok(bytes) => {
                        outgoing = bytes;
                        saved = 1
                    }
                    Err(mpsc::RecvTimeoutError::Disconnected) => break,
                    Err(_) => {}
                }
            }
            Ok(())
        };
        if let Err(e) = work(&send) {
            #[cfg(test)]
            eprintln!("peer error {e:?}");
            let _ = send.send(Event::Error(format!("Сеанс завершён. {e}")));
        }
    });
    Exchange {
        tx,
        rx,
        worker: Some(worker),
    }
}
#[cfg(test)]
mod tests {
    use super::*;
    fn receive(e: &Exchange) -> Vec<u8> {
        loop {
            match e.rx.recv_timeout(Duration::from_secs(4)).unwrap() {
                Event::Remote(v) => return v,
                Event::Error(s) => panic!("{s}"),
                _ => {}
            }
        }
    }
    #[test]
    fn local_session() {
        let data = vec![34; 180500];
        let (a, invite) = host("127.0.0.1", data.clone()).unwrap();
        let b = join(&invite).unwrap();
        assert_eq!(receive(&b), data);
        b.tx.send(vec![5; 5]).unwrap();
        assert_eq!(receive(&a), vec![5; 5]);
        a.tx.send(vec![8; 3]).unwrap();
        assert_eq!(receive(&b), vec![8; 3]);
        assert!(join("bad").is_err())
    }
}
