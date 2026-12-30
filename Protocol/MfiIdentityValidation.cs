using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Iap2Loc.Protocol;

internal sealed record MfiValidation(bool FilesPresent, bool Valid, string Message, string? ExpiresOn = null);

/// <summary>Offline format, time and proof-of-possession checks. This is not Apple's MFi trust decision.</summary>
internal static class MfiIdentityValidation
{
    public static MfiValidation Check(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
            return new(false, false, "未配置 MFi 身份。");

        var keyPath = Path.Combine(directory, "identity.pk8");
        var certificatePath = Path.Combine(directory, "certificate.p7b");
        if (!File.Exists(keyPath) || !File.Exists(certificatePath))
            return new(false, false, "目录中需要同时存在 certificate.p7b 和 identity.pk8。");

        byte[]? privateBytes = null;
        var certificates = new X509Certificate2Collection();
        try
        {
            privateBytes = File.ReadAllBytes(keyPath);
            using var privateKey = ECDsa.Create();
            try
            {
                privateKey.ImportPkcs8PrivateKey(privateBytes, out var read);
                if (read != privateBytes.Length ||
                    privateKey.ExportParameters(false).Curve.Oid.Value != "1.2.840.10045.3.1.7")
                    return new(true, false, "identity.pk8 必须是完整的 P-256 PKCS#8 私钥。");
            }
            catch (CryptographicException)
            {
                return new(true, false, "identity.pk8 无法解析为 P-256 PKCS#8 私钥。");
            }

            var certificateBytes = File.ReadAllBytes(certificatePath);
            try
            {
                if (X509Certificate2.GetCertContentType(certificateBytes) != X509ContentType.Pkcs7)
                    return new(true, false, "certificate.p7b 不是 PKCS#7 证书包。");
                certificates.Import(certificateBytes);
            }
            catch (CryptographicException)
            {
                return new(true, false, "certificate.p7b 无法解析。");
            }

            if (certificates.Count == 0)
                return new(true, false, "certificate.p7b 中没有证书。");

            var challenge = RandomNumberGenerator.GetBytes(32);
            var signature = privateKey.SignHash(challenge, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
            var now = DateTime.UtcNow;
            var matching = false;
            string? expiry = null;
            foreach (var certificate in certificates)
            {
                using var publicKey = certificate.GetECDsaPublicKey();
                if (publicKey is null || publicKey.KeySize != 256 || !publicKey.VerifyHash(challenge, signature,
                        DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
                    continue;

                matching = true;
                if (now >= certificate.NotBefore.ToUniversalTime() && now <= certificate.NotAfter.ToUniversalTime())
                {
                    expiry = certificate.NotAfter.ToUniversalTime().ToString("yyyy-MM-dd");
                    return new(true, true, "离线校验通过：证书与私钥匹配，签名正常，证书在有效期内。", expiry);
                }
            }

            return matching
                ? new(true, false, "与私钥匹配的证书已过期或尚未生效。")
                : new(true, false, "certificate.p7b 中没有与 identity.pk8 匹配的证书。");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or ArgumentException or NotSupportedException)
        {
            return new(true, false, "无法读取或验证 MFi 文件，请检查格式、权限和本地下载状态。");
        }
        finally
        {
            if (privateBytes is not null) CryptographicOperations.ZeroMemory(privateBytes);
            foreach (var certificate in certificates) certificate.Dispose();
        }
    }
}
