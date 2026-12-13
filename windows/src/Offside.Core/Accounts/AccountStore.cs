using System.Security.Cryptography;
using System.Text.Json;
using Offside.Core.Settings;

namespace Offside.Core.Accounts;

/// <summary>Cifra os dados das contas. A app usa a DPAPI do Windows, ligada ao utilizador.</summary>
public interface ISecretProtector
{
    byte[] Protect(byte[] plain);

    /// <summary>Lança <see cref="CryptographicException"/> quando os dados não se podem decifrar.</summary>
    byte[] Unprotect(byte[] sealedData);
}

/// <summary>Guarda a lista de contas num ficheiro cifrado, porque tem as passwords.</summary>
public sealed class AccountStore(string filePath, ISecretProtector protector)
{
    /// <summary>
    /// Sem ficheiro, a lista começa vazia. Um ficheiro que não se decifra (de outro utilizador do
    /// Windows, ou estragado) também dá uma lista vazia.
    /// </summary>
    public async Task<AccountList> LoadAsync(CancellationToken ct = default)
    {
        byte[] stored;
        try
        {
            stored = await File.ReadAllBytesAsync(filePath, ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return new AccountList();
        }

        try
        {
            var plain = protector.Unprotect(stored);
            try
            {
                return JsonSerializer.Deserialize(plain, AccountJsonContext.Default.AccountList) ?? new AccountList();
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plain);
            }
        }
        catch (Exception e) when (e is CryptographicException or JsonException or NotSupportedException
                                      or ArgumentException or FormatException)
        {
            return new AccountList();
        }
    }

    public async Task SaveAsync(AccountList list, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(list);
        var plain = JsonSerializer.SerializeToUtf8Bytes(list, AccountJsonContext.Default.AccountList);
        byte[] sealedData;
        try
        {
            sealedData = protector.Protect(plain);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
        await AtomicFile.WriteAllBytesAsync(filePath, sealedData, ct).ConfigureAwait(false);
    }
}
