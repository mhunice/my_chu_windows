using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace MyChu_WinUI.Features.FriendSchedule;

/// <summary>AES-256-GCM 载荷封装（对照 friend_schedule_transfer_codec.dart）。</summary>
public sealed class FriendScheduleTransferCipher
{
    public const int MaxPlaintextBytes = 1024 * 1024;

    private static readonly Regex TokenPattern = new("^[a-f0-9]{64}$", RegexOptions.Compiled);
    private static readonly Regex KeyPattern = new("^[A-Za-z0-9_-]{43}$", RegexOptions.Compiled);
    private static readonly Regex PayloadPattern = new("^[A-Za-z0-9_-]+$", RegexOptions.Compiled);

    private readonly byte[] _keyBytes;
    private readonly byte[] _aad;

    public string ShareId { get; }

    public FriendScheduleTransferCipher(string shareId, string key)
    {
        if (!TokenPattern.IsMatch(shareId) || !KeyPattern.IsMatch(key))
        {
            throw new FormatException("invalid_key");
        }
        var keyBytes = Decode(key);
        if (keyBytes.Length != 32 || Encode(keyBytes) != key)
        {
            throw new FormatException("invalid_key");
        }
        ShareId = shareId;
        _keyBytes = keyBytes;
        _aad = Encoding.UTF8.GetBytes($"mychu.schedule.mailbox.v1:{shareId}");
    }

    /// <summary>生成随机会话：shareId = sha256(random32) 十六进制，key = base64url(random32)。</summary>
    public static (string ShareId, string Key) Create()
    {
        var shareId = Convert.ToHexString(SHA256.HashData(RandomNumberGenerator.GetBytes(32)))
            .ToLowerInvariant();
        var key = Encode(RandomNumberGenerator.GetBytes(32));
        return (shareId, key);
    }

    public static string RandomToken() => Encode(RandomNumberGenerator.GetBytes(32));

    public string Encrypt(byte[] plaintext)
    {
        if (plaintext.Length == 0 || plaintext.Length > MaxPlaintextBytes)
        {
            throw new FormatException("payload_too_large");
        }
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[plaintext.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(_keyBytes, 16))
        {
            aes.Encrypt(nonce, plaintext, cipher, tag, _aad);
        }
        var combined = new byte[12 + cipher.Length + 16];
        Buffer.BlockCopy(nonce, 0, combined, 0, 12);
        Buffer.BlockCopy(cipher, 0, combined, 12, cipher.Length);
        Buffer.BlockCopy(tag, 0, combined, 12 + cipher.Length, 16);
        return Encode(combined);
    }

    public byte[] Decrypt(string payload)
    {
        if (payload.Length > 1400000 || !PayloadPattern.IsMatch(payload))
        {
            throw new FormatException("invalid_document");
        }
        byte[] bytes;
        try
        {
            bytes = Decode(payload);
        }
        catch (FormatException)
        {
            throw new FormatException("invalid_document");
        }
        if (bytes.Length <= 28 || bytes.Length > MaxPlaintextBytes + 28)
        {
            throw new FormatException("invalid_document");
        }
        var nonce = bytes[..12];
        var cipher = bytes[12..^16];
        var tag = bytes[^16..];
        var plain = new byte[cipher.Length];
        try
        {
            using var aes = new AesGcm(_keyBytes, 16);
            aes.Decrypt(nonce, cipher, tag, plain, _aad);
        }
        catch (CryptographicException)
        {
            throw new FormatException("invalid_document");
        }
        return plain;
    }

    private static string Encode(byte[] bytes) =>
        Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_').TrimEnd('=');

    private static byte[] Decode(string text)
    {
        var padded = text.Replace('-', '+').Replace('_', '/');
        padded += new string('=', (4 - padded.Length % 4) % 4);
        return Convert.FromBase64String(padded);
    }
}
