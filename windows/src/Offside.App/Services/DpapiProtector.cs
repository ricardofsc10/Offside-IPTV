using System.Security.Cryptography;
using Offside.Core.Accounts;

namespace Offside.App.Services;

/// <summary>
/// Encripta as contas com a chave do utilizador do Windows (DPAPI). Só esta conta do Windows,
/// neste PC, as consegue ler. É o equivalente ao Android Keystore.
/// </summary>
public sealed class DpapiProtector : ISecretProtector
{
    // Separa estes dados dos de outras apps que também usem a DPAPI.
    private static readonly byte[] Entropy = "offside-iptv-accounts-v1"u8.ToArray();

    public byte[] Protect(byte[] plain) => ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser);

    public byte[] Unprotect(byte[] sealedData) => ProtectedData.Unprotect(sealedData, Entropy, DataProtectionScope.CurrentUser);
}
