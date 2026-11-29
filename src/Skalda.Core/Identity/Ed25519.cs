using System.Numerics;
using System.Security.Cryptography;

namespace Skalda.Core.Identity;

/// <summary>
/// Ed25519 signatures (RFC 8032, pure Ed25519) written on top of <see cref="BigInteger"/>, so Core needs no
/// extra package. Signing takes a few milliseconds, which is fine for signing edits. Not constant-time:
/// it protects the integrity of an edit log, not against a local side-channel attacker.
/// </summary>
public static class Ed25519
{
    public const int SeedSize = 32, PublicKeySize = 32, SignatureSize = 64;

    private static readonly BigInteger P = BigInteger.Pow(2, 255) - 19;
    private static readonly BigInteger L = BigInteger.Pow(2, 252) + BigInteger.Parse("27742317777372353535851937790883648493");
    private static readonly BigInteger D = Mod(-121665 * Inv(121666));
    private static readonly BigInteger SqrtM1 = BigInteger.ModPow(2, (P - 1) / 4, P);
    private static readonly Point Base = MakeBase();

    private readonly record struct Point(BigInteger X, BigInteger Y, BigInteger Z, BigInteger T);

    public static byte[] GenerateSeed() => RandomNumberGenerator.GetBytes(SeedSize);

    public static byte[] GetPublicKey(byte[] seed)
    {
        CheckSeed(seed);
        var (a, _) = Expand(seed);
        return Encode(Multiply(a, Base));
    }

    public static byte[] Sign(byte[] seed, byte[] message)
    {
        CheckSeed(seed);
        var (a, prefix) = Expand(seed);
        var publicKey = Encode(Multiply(a, Base));
        var r = HashToScalar(prefix, message);
        var rEnc = Encode(Multiply(r, Base));
        var k = HashToScalar(rEnc, publicKey, message);
        var s = (r + k * a) % L;
        var sig = new byte[SignatureSize];
        rEnc.CopyTo(sig, 0);
        ToLittleEndian(s, 32).CopyTo(sig, 32);
        return sig;
    }

    public static bool Verify(byte[] publicKey, byte[] message, byte[] signature)
    {
        if (publicKey is not { Length: PublicKeySize } || signature is not { Length: SignatureSize }) return false;
        var a = Decode(publicKey);
        var r = Decode(signature.AsSpan(0, 32));
        if (a is null || r is null) return false;
        var s = new BigInteger(signature.AsSpan(32, 32), isUnsigned: true);
        if (s >= L) return false;
        var k = HashToScalar(signature.AsSpan(0, 32).ToArray(), publicKey, message);
        var left = Multiply(s, Base);
        var right = Add(r.Value, Multiply(k, a.Value));
        return Equal(left, right);
    }

    private static void CheckSeed(byte[] seed)
    {
        if (seed is not { Length: SeedSize }) throw new ArgumentException("An Ed25519 seed is 32 bytes.", nameof(seed));
    }

    private static (BigInteger A, byte[] Prefix) Expand(byte[] seed)
    {
        var h = SHA512.HashData(seed);
        var a = h.AsSpan(0, 32).ToArray();
        a[0] &= 248; a[31] &= 127; a[31] |= 64;
        return (new BigInteger(a, isUnsigned: true), h[32..]);
    }

    private static BigInteger HashToScalar(params byte[][] parts)
    {
        var all = parts.SelectMany(p => p).ToArray();
        return new BigInteger(SHA512.HashData(all), isUnsigned: true) % L;
    }

    private static BigInteger Mod(BigInteger v) { var r = v % P; return r < 0 ? r + P : r; }
    private static BigInteger Inv(BigInteger v) => BigInteger.ModPow(Mod(v), P - 2, P);

    private static Point MakeBase()
    {
        var y = Mod(4 * Inv(5));
        var x = RecoverX(y, 0)!.Value;
        return new Point(x, y, 1, Mod(x * y));
    }

    private static BigInteger? RecoverX(BigInteger y, int sign)
    {
        var x2 = Mod((y * y - 1) * Inv(D * y * y + 1));
        if (x2.IsZero) return sign != 0 ? null : BigInteger.Zero;
        var x = BigInteger.ModPow(x2, (P + 3) / 8, P);
        if (!Mod(x * x - x2).IsZero) x = Mod(x * SqrtM1);
        if (!Mod(x * x - x2).IsZero) return null;
        if ((x.IsEven ? 0 : 1) != sign) x = P - x;
        return x;
    }

    private static Point Add(Point p, Point q)
    {
        var a = Mod((p.Y - p.X) * (q.Y - q.X));
        var b = Mod((p.Y + p.X) * (q.Y + q.X));
        var c = Mod(p.T * 2 * D * q.T);
        var d = Mod(p.Z * 2 * q.Z);
        var e = b - a; var f = d - c; var g = d + c; var h = b + a;
        return new Point(Mod(e * f), Mod(g * h), Mod(f * g), Mod(e * h));
    }

    private static Point Multiply(BigInteger s, Point p)
    {
        var q = new Point(0, 1, 1, 0);
        while (s > 0)
        {
            if (!s.IsEven) q = Add(q, p);
            p = Add(p, p);
            s >>= 1;
        }
        return q;
    }

    private static bool Equal(Point p, Point q) =>
        Mod(p.X * q.Z - q.X * p.Z).IsZero && Mod(p.Y * q.Z - q.Y * p.Z).IsZero;

    private static byte[] Encode(Point p)
    {
        var zi = Inv(p.Z);
        var x = Mod(p.X * zi);
        var y = Mod(p.Y * zi);
        var bytes = ToLittleEndian(y, 32);
        if (!x.IsEven) bytes[31] |= 0x80;
        return bytes;
    }

    private static Point? Decode(ReadOnlySpan<byte> s)
    {
        var copy = s.ToArray();
        var sign = copy[31] >> 7;
        copy[31] &= 0x7f;
        var y = new BigInteger(copy, isUnsigned: true);
        if (y >= P) return null;
        var x = RecoverX(y, sign);
        return x is null ? null : new Point(x.Value, y, 1, Mod(x.Value * y));
    }

    private static byte[] ToLittleEndian(BigInteger v, int length)
    {
        var raw = v.ToByteArray(isUnsigned: true);
        var result = new byte[length];
        raw.AsSpan(0, Math.Min(raw.Length, length)).CopyTo(result);
        return result;
    }
}
