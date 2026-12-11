using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;

namespace FleetWatch.Web.Security;

public sealed record OperatorAccount(string Name, string Role, string PasswordHash);

public sealed class OperatorAccounts
{
    public const string RevisionClaim = "fleetwatch:credential-revision";
    private readonly Dictionary<string, OperatorAccount> accounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly PasswordHasher<OperatorAccount> hasher = new();

    public OperatorAccounts(IConfiguration configuration)
    {
        foreach (var role in new[] { "Administrator", "MaintenanceOperator", "Viewer" })
        {
            var entry = configuration.GetSection($"FleetWatch:Operators:{role}");
            var hash = entry["PasswordHash"];
            if (string.IsNullOrWhiteSpace(hash))
            {
                continue;
            }

            var name = entry["Name"]?.Trim();
            if (string.IsNullOrEmpty(name) || name.Length > 80 || name.Any(char.IsControl) ||
                !accounts.TryAdd(name, new(name, role, hash)))
            {
                throw new InvalidOperationException("Each configured operator needs a valid, distinct account name.");
            }
        }
    }

    public bool HasAccounts => accounts.Count > 0;

    public OperatorAccount? Authenticate(string name, string password)
    {
        if (name.Length > 80 || password.Length is < 1 or > 256 ||
            !accounts.TryGetValue(name, out var account))
        {
            return null;
        }

        try
        {
            return hasher.VerifyHashedPassword(account, account.PasswordHash, password) == PasswordVerificationResult.Failed
                ? null : account;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    public static string Hash(string password) =>
        new PasswordHasher<OperatorAccount>().HashPassword(new("", "", ""), password);

    public static string Revision(OperatorAccount account) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(account.PasswordHash)));

    public bool IsCurrent(ClaimsPrincipal principal) =>
        principal.Identity?.Name is { } name && accounts.TryGetValue(name, out var account) &&
        principal.FindFirstValue(ClaimTypes.Role) == account.Role &&
        principal.Claims.Count(claim => claim.Type == ClaimTypes.Role) == 1 &&
        principal.FindFirstValue(RevisionClaim) == Revision(account);
}
