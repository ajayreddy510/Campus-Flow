using System.Security.Cryptography;
using CampusFlow.Api.Data;
using CampusFlow.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace CampusFlow.Api.Core;

/// <summary>Holds the RSA key that signs access tokens (RS256) and publishes its public half as a JWKS.</summary>
public class SigningKeyService(AppOptions options)
{
    private RsaSecurityKey? _key;

    public RsaSecurityKey Key => _key ?? throw new InvalidOperationException("Signing key is not loaded yet.");

    public async Task LoadAsync(AppDbContext db)
    {
        var pem = options.JwtPrivateKeyPem;
        if (pem == null)
        {
            const string name = "jwt-signing-key";
            var row = await db.Secrets.FirstOrDefaultAsync(s => s.Name == name);
            if (row == null)
            {
                using var fresh = RSA.Create(2048);
                row = new AppSecret { Name = name, Value = fresh.ExportPkcs8PrivateKeyPem() };
                db.Secrets.Add(row);
                await db.SaveChangesAsync();
            }
            pem = row.Value;
        }
        var rsa = RSA.Create();
        rsa.ImportFromPem(pem);
        var thumbprint = SHA256.HashData(rsa.ExportSubjectPublicKeyInfo());
        _key = new RsaSecurityKey(rsa) { KeyId = Base64UrlEncoder.Encode(thumbprint)[..16] };
    }

    public object PublicJwks()
    {
        var p = Key.Rsa.ExportParameters(false);
        return new
        {
            keys = new[]
            {
                new { kty = "RSA", use = "sig", alg = "RS256", kid = Key.KeyId, n = Base64UrlEncoder.Encode(p.Modulus), e = Base64UrlEncoder.Encode(p.Exponent) }
            }
        };
    }
}
