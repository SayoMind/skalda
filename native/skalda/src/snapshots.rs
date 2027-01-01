use super::*;
use serde::Deserialize;
use std::io::Read;

#[derive(Deserialize)]
struct Snapshot {
    v: u32,
    meta: Meta,
    blocks: Vec<Block>,
}
#[derive(Deserialize)]
struct Meta {
    #[serde(alias = "title")]
    #[serde(rename = "Title")]
    title: String,
}
#[derive(Deserialize)]
struct Block {
    id: String,
    #[serde(rename = "type")]
    kind: String,
    parent: Option<String>,
    sort: String,
    content: String,
    props: String,
}

fn decode(id: &str, hex: &str, budget: &mut usize) -> Option<Page> {
    if hex.len() % 2 != 0 || !hex.is_ascii() || *budget == 0 {
        return None;
    }
    let bytes = (0..hex.len())
        .step_by(2)
        .map(|i| u8::from_str_radix(&hex[i..i + 2], 16))
        .collect::<Result<Vec<_>, _>>()
        .ok()?;
    let limit = (*budget).min(8 << 20);
    let mut buf = Vec::new();
    let result = flate2::read::GzDecoder::new(bytes.as_slice())
        .take(limit as u64 + 1)
        .read_to_end(&mut buf);
    *budget = budget.saturating_sub(buf.len());
    result.ok()?;
    if buf.len() > limit {
        return None;
    }
    let mut snap: Snapshot = serde_json::from_slice(&buf).ok()?;
    if snap.v != 1 || snap.blocks.len() > 50_000 {
        return None;
    }
    snap.blocks.sort_by(|a, b| a.sort.cmp(&b.sort));
    let mut data = Rows {
        pages: vec![Page {
            title: snap.meta.title,
            ..Default::default()
        }],
        links: vec![(id.into(), String::new())],
        covers: vec![String::new()],
        ..Default::default()
    };
    let mut ids = std::collections::HashSet::new();
    ids.insert(id.to_owned());
    for block in snap.blocks {
        if block.id.is_empty()
            || !ids.insert(block.id.clone())
            || matches!(
                block.kind.as_str(),
                "image"
                    | "file"
                    | "synced_ref"
                    | "linked_view"
                    | "link_to_page"
                    | "database"
                    | "page"
            )
        {
            return None;
        }
        let parent = block.parent.unwrap_or_else(|| id.to_owned());
        data.nodes.entry(parent).or_default().push(parse_node(
            block.id,
            block.kind,
            &block.content,
            &block.props,
        ));
    }
    let mut pending = vec![id];
    let mut count = 0;
    while let Some(parent) = pending.pop() {
        count += 1;
        if let Some(nodes) = data.nodes.get(parent) {
            pending.extend(nodes.iter().map(|n| n.id.as_str()))
        }
    }
    if count != ids.len() {
        return None;
    }
    assemble(&mut data, Path::new(""), None).ok()?;
    data.pages.pop()
}
pub(super) fn history(db: Db, data: &mut Rows) -> Result<(), String> {
    let mut present = false;
    query(
        db,
        c"SELECT 1 FROM sqlite_master WHERE type='table' AND name='snapshots'",
        |_| present = true,
    )?;
    if !present {
        return Ok(());
    }
    let index: std::collections::HashMap<_, _> = data
        .links
        .iter()
        .enumerate()
        .map(|(i, (key, _))| (key.as_str(), i))
        .collect();
    let mut budget = 64usize << 20;
    query(db,c"WITH ranked AS (SELECT rowid AS rid,page_id,created_at,length(payload) AS n,row_number() OVER (PARTITION BY page_id ORDER BY created_at DESC,rowid DESC) AS seq FROM snapshots WHERE length(payload) BETWEEN 1 AND 8388608), bounded AS (SELECT rid,sum(n) OVER (ORDER BY created_at DESC,rid DESC) AS total FROM ranked WHERE seq<=30) SELECT page_id,created_at,hex(payload) FROM bounded JOIN snapshots ON snapshots.rowid=rid WHERE total<=50331648 ORDER BY created_at DESC,rid DESC LIMIT 10000",|r|{
        let Some(&i)=index.get(r[0].as_str()) else{return};
        let page=&mut data.pages[i];
        if page.tracker.is_some()||page.history.len()>=30||page.assets.len()>256{return}
        let Some(time)=r[1].parse().ok().and_then(chrono::DateTime::from_timestamp_millis) else{return};
        let Some(mut past)=decode(&r[0],&r[2],&mut budget) else{return};
        past.assets=page.assets.clone();
        past.photo=page.photo;
        past.cover=page.cover;
        let mut rev=crate::journal::Revision::from(&past);
        rev.stamp=time.with_timezone(&chrono::Local).format("%d.%m.%Y  ·  %H:%M:%S").to_string();
        page.history.push(rev);
    })
}

#[test]
fn version_roundtrip() {
    use std::io::Write;
    let json = serde_json::json!({"v":1,"meta":{"Title":"Ранее"},"blocks":[
        {"id":"two","type":"paragraph","parent":"one","sort":"b","content":"[{\"t\":\"Внутри\"}]","props":"{}"},
        {"id":"one","type":"toggle","parent":"p","sort":"a","content":"[{\"t\":\"Список\"}]","props":"{}"}
    ]});
    let mut gz = flate2::write::GzEncoder::new(vec![], Default::default());
    gz.write_all(json.to_string().as_bytes()).unwrap();
    let hex = gz
        .finish()
        .unwrap()
        .iter()
        .map(|b| format!("{b:02X}"))
        .collect::<String>();
    let old = decode("p", &hex, &mut 65536).unwrap();
    assert_eq!(old.text, ">> Список\n  Внутри");
    assert_eq!(old.title, "Ранее");
    assert!(decode("p", &hex, &mut 5).is_none());
    assert!(decode("p", "FFFF", &mut 65536).is_none());
    assert!(decode("different", &hex, &mut 65536).is_none());
}
