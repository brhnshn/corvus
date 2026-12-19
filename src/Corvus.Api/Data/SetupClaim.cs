using System.Security.Cryptography;
using System.Text;
using Corvus.Api.Models;
using Corvus.Api.Services.Auth;

namespace Corvus.Api.Data;

public sealed partial class SetupStore
{
    private static byte[] Digest(string code) => SHA256.HashData(Encoding.UTF8.GetBytes(code));

    public string? IssueCode()
    {
        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        using var c = Open();
        using var cmd = Query(c, null, """
            UPDATE hub_setup SET code_digest=$digest,expires=unixepoch()+600,attempts=0
            WHERE singleton=1 AND step=1 AND NOT EXISTS(SELECT 1 FROM users)
            """, ("$digest",Digest(code)));
        return cmd.ExecuteNonQuery() == 1 ? code : null;
    }

    public bool Claim(SetupClaim request)
    {
        var name = request.Username?.Trim();
        if (name is not { Length: >= 3 and <= 80 } || name.Any(char.IsControl) ||
            name.Equals("anonymous",StringComparison.OrdinalIgnoreCase) ||
            request.Password is not { Length: >= PasswordHasher.MinPasswordLength and <= 512 } ||
            string.IsNullOrWhiteSpace(request.Password) || request.Code is not { Length: > 0 and <= 128 })
            return false;
        using var c = Open();
        using var tx = c.BeginTransaction(deferred:false);
        using var code = Query(c,tx,"""
            SELECT code_digest FROM hub_setup WHERE step=1 AND expires>unixepoch()
            AND attempts<5 AND NOT EXISTS(SELECT 1 FROM users)
            """);
        if (code.ExecuteScalar() is not byte[] digest) return false;
        if (!CryptographicOperations.FixedTimeEquals(digest, Digest(request.Code.Trim().ToUpperInvariant())))
        {
            using var fail = Query(c,tx,"UPDATE hub_setup SET attempts=attempts+1 WHERE singleton=1");
            fail.ExecuteNonQuery();
            tx.Commit();
            return false;
        }
        using var create = Query(c,tx,"""
            INSERT INTO users(id,username,password_hash,role,created_at)
                VALUES($id,$name,$hash,'admin',$now);
            INSERT INTO settings(key,value,updated_at) VALUES('registration_enabled','false',$now)
                ON CONFLICT(key) DO UPDATE SET value='false', updated_at=$now;
            UPDATE hub_setup SET step=2,revision=1,permissions=0,code_digest=NULL,expires=NULL,attempts=0 WHERE singleton=1;
            DELETE FROM user_sessions;
            UPDATE mcp_connections SET revoked=1;
            UPDATE automations SET enabled=0,revision=revision+1 WHERE system_id='local-host' AND enabled=1;
            """, ("$id", Guid.NewGuid().ToString("N")), ("$name", name),
            ("$hash", PasswordHasher.Hash(request.Password)), ("$now", DateTime.UtcNow.ToString("O")));
        create.ExecuteNonQuery();
        Audit(c,tx,name,"setup_claim");
        tx.Commit();
        return true;
    }
}
