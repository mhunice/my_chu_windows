using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MyChu_WinUI.Features.Zhihuishu;

public enum ZhihuishuCryptoModule
{
    Home = 13,
    Smart = 6,
    Exam = 3,
}

/// <summary>
/// 智慧树请求体 AES-128-CBC/PKCS7 加解密与 RSA 动态密钥握手
/// （对照 Flutter <c>zhihuishu_crypto.dart</c>）。
/// </summary>
public static class ZhihuishuCrypto
{
    public const string DefaultIv = "1g3qqdh4jvbskb9x";
    public const string PublicKeySpkiBase64 =
        "MIGfMA0GCSqGSIb3DQEBAQUAA4GNADCBiQKBgQCgfZmpLpPEpEFRKBe+ZjWJUjPe+7qg7pGq" +
        "cfN3j2egJ8H2mrKwaEqZEnPnpi2O3hN8HRyaFozDOp8gwZiYfiIZjWy0Jr/FNAiiKYh5bq0G" +
        "sEn+ieMmRyJg/+i1rqizhvCXvFdrdGhFTw5EBwTpsGdwe1utdlrvIJUAFWj9Yh4qbQIDAQAB";

    public static string DefaultKey(ZhihuishuCryptoModule module) => module switch
    {
        ZhihuishuCryptoModule.Home => "7q9oko0vqb3la20r",
        ZhihuishuCryptoModule.Smart => "hw2fdlwcj4cs1mx7",
        ZhihuishuCryptoModule.Exam => "onbfhdyvz8x7otrp",
        _ => throw new ArgumentOutOfRangeException(nameof(module)),
    };

    public static string EncryptJson(JsonElement payload, string key) =>
        EncryptRaw(payload.GetRawText(), key);

    public static string EncryptJson(object payload, string key) =>
        EncryptRaw(JsonSerializer.Serialize(payload), key);

    public static string EncryptRaw(string plainText, string key)
    {
        var plain = Encoding.UTF8.GetBytes(plainText);
        var keyBytes = Encoding.UTF8.GetBytes(key);
        var ivBytes = Encoding.UTF8.GetBytes(DefaultIv);
        if (keyBytes.Length != 16 || ivBytes.Length != 16)
            throw new InvalidOperationException("Invalid AES key or IV length");
        if (plain.Length > 65536)
            throw new InvalidOperationException("Payload exceeds 64KiB limit");
        using var aes = Aes.Create();
        aes.Key = keyBytes;
        aes.IV = ivBytes;
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        using var encryptor = aes.CreateEncryptor();
        var cipher = encryptor.TransformFinalBlock(plain, 0, plain.Length);
        return Convert.ToBase64String(cipher);
    }

    public static string EncryptEmptySmartHeader(string smartKey) => EncryptRaw(string.Empty, smartKey);

    public static string DecryptRaw(string base64Cipher, string key)
    {
        var cipherBytes = Convert.FromBase64String(base64Cipher);
        var keyBytes = Encoding.UTF8.GetBytes(key);
        var ivBytes = Encoding.UTF8.GetBytes(DefaultIv);
        if (keyBytes.Length != 16 || ivBytes.Length != 16)
            throw new InvalidOperationException("Invalid AES key or IV length");
        using var aes = Aes.Create();
        aes.Key = keyBytes;
        aes.IV = ivBytes;
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        using var decryptor = aes.CreateDecryptor();
        var plain = decryptor.TransformFinalBlock(cipherBytes, 0, cipherBytes.Length);
        return Encoding.UTF8.GetString(plain);
    }

    /// <summary>
    /// RSA 公钥 PKCS#1 加密 {"module": module}，得到握手参数 uid。
    /// </summary>
    public static string HandshakeParameter(ZhihuishuCryptoModule module)
    {
        ValidateModule(module);
        using var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(PublicKeySpkiBase64), out _);
        var plain = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { module = (int)module }));
        return Convert.ToBase64String(rsa.Encrypt(plain, RSAEncryptionPadding.Pkcs1));
    }

    /// <summary>
    /// 用公钥做 PKCS#1 "解密"（c^e mod n）恢复服务端下发的 AES 密钥。
    /// </summary>
    public static string RecoverKey(string signedPayloadBase64, ZhihuishuCryptoModule expectedModule)
    {
        ValidateModule(expectedModule);
        if (signedPayloadBase64.Length > 1024)
            throw new InvalidOperationException("Invalid signed key size");
        var (modulus, exponent, modLen) = ReadPublicKey();
        var cipherBytes = Convert.FromBase64String(signedPayloadBase64);
        if (cipherBytes.Length != modLen)
            throw new InvalidOperationException("Invalid RSA block length");
        var c = new BigInteger(cipherBytes, isUnsigned: true, isBigEndian: true);
        if (c >= modulus)
            throw new InvalidOperationException("RSA representative out of range");
        var m = BigInteger.ModPow(c, exponent, modulus);
        var block = ToFixedBytes(m, modLen);
        if (block.Length != 128 || block[0] != 0 || block[1] != 1)
            throw new InvalidOperationException("Invalid RSA PKCS#1 padding");
        var i = 2;
        while (i < block.Length && block[i] == 0xff) i++;
        if (i < 10 || i >= block.Length - 1 || block[i] != 0)
            throw new InvalidOperationException("Invalid RSA PKCS#1 separator");
        var json = Encoding.UTF8.GetString(block, i + 1, block.Length - i - 1);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (!root.TryGetProperty("module", out var moduleValue) ||
            moduleValue.ValueKind != JsonValueKind.Number ||
            moduleValue.GetInt32() != (int)expectedModule ||
            !root.TryGetProperty("cKey", out var keyValue) ||
            keyValue.ValueKind != JsonValueKind.String)
            throw new InvalidOperationException("Mismatched handshake module");
        var cKey = keyValue.GetString() ?? string.Empty;
        if (Encoding.UTF8.GetByteCount(cKey) != 16)
            throw new InvalidOperationException("Invalid recovered AES key length");
        return cKey;
    }

    private static (BigInteger Modulus, BigInteger Exponent, int ModLen) ReadPublicKey()
    {
        using var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(PublicKeySpkiBase64), out _);
        var parameters = rsa.ExportParameters(false);
        var modulus = new BigInteger(parameters.Modulus!, isUnsigned: true, isBigEndian: true);
        var exponent = new BigInteger(parameters.Exponent!, isUnsigned: true, isBigEndian: true);
        return (modulus, exponent, parameters.Modulus!.Length);
    }

    private static byte[] ToFixedBytes(BigInteger value, int length)
    {
        var bytes = value.ToByteArray(isUnsigned: true, isBigEndian: true);
        if (bytes.Length == length) return bytes;
        var result = new byte[length];
        if (bytes.Length < length)
        {
            Array.Copy(bytes, 0, result, length - bytes.Length, bytes.Length);
        }
        else
        {
            Array.Copy(bytes, bytes.Length - length, result, 0, length);
        }
        return result;
    }

    private static void ValidateModule(ZhihuishuCryptoModule module)
    {
        if (module is not (ZhihuishuCryptoModule.Home or ZhihuishuCryptoModule.Smart or ZhihuishuCryptoModule.Exam))
            throw new ArgumentOutOfRangeException(nameof(module));
    }
}
