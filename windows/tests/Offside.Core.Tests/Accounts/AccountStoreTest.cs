using System.Security.Cryptography;
using System.Text;
using Offside.Core.Accounts;

namespace Offside.Core.Tests.Accounts;

public sealed class AccountStoreTest : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "offside-tests-" + Guid.NewGuid().ToString("N"));

    private string FilePath => Path.Combine(folder, "contas", "accounts.bin");

    public void Dispose()
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public async Task SemFicheiroAListaEstaVazia()
    {
        var list = await new AccountStore(FilePath, new PlainProtector()).LoadAsync();
        Assert.Empty(list.Accounts);
        Assert.Null(list.ActiveId);
    }

    [Fact]
    public async Task GuardaELeAMesmaLista()
    {
        var store = new AccountStore(FilePath, new PlainProtector());
        var account = new Account("a", "Casa", "http://example.test:8080", "test", "example", "http://example.test/epg.xml", HideNewCategories: true);
        await store.SaveAsync(new AccountList([account], "a"));

        var loaded = await store.LoadAsync();
        Assert.Equal("a", loaded.ActiveId);
        Assert.Equal(account, Assert.Single(loaded.Accounts));
        Assert.Equal("library-a.db", loaded.Accounts[0].DatabaseName);
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(FilePath)!));
    }

    [Fact]
    public async Task OFicheiroNaoTemAsCredenciaisEmClaro()
    {
        var store = new AccountStore(FilePath, new PlainProtector());
        await store.SaveAsync(new AccountList([new Account("a", "Casa", "http://example.test", "test", "example")], "a"));
        var stored = Encoding.UTF8.GetString(await File.ReadAllBytesAsync(FilePath));
        Assert.DoesNotContain("example", stored);
    }

    [Fact]
    public async Task GuardarDeNovoSubstituiOFicheiro()
    {
        var store = new AccountStore(FilePath, new PlainProtector());
        await store.SaveAsync(new AccountList([new Account("a", "Casa", "http://example.test", "test", "test")], "a"));
        await store.SaveAsync(new AccountList());
        Assert.Empty((await store.LoadAsync()).Accounts);
    }

    [Fact]
    public async Task UmFicheiroQueNaoSeDecifraDaUmaListaVazia()
    {
        await new AccountStore(FilePath, new PlainProtector())
            .SaveAsync(new AccountList([new Account("a", "Casa", "http://example.test", "test", "test")], "a"));
        var list = await new AccountStore(FilePath, new FailingProtector()).LoadAsync();
        Assert.Empty(list.Accounts);
    }

    [Fact]
    public async Task UmFicheiroEstragadoDaUmaListaVazia()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        await File.WriteAllBytesAsync(FilePath, PlainProtector.Seal("isto não é JSON"u8.ToArray()));
        var list = await new AccountStore(FilePath, new PlainProtector()).LoadAsync();
        Assert.Empty(list.Accounts);
    }
}

/// <summary>Uma cifra de brincar, só para os testes: troca os bytes, para o JSON não ficar legível.</summary>
internal sealed class PlainProtector : ISecretProtector
{
    public static byte[] Seal(byte[] plain) => plain.Select(b => (byte)(b ^ 0x5A)).ToArray();

    public byte[] Protect(byte[] plain) => Seal(plain);

    public byte[] Unprotect(byte[] sealedData) => Seal(sealedData);
}

/// <summary>Como a DPAPI com um ficheiro de outro utilizador do Windows.</summary>
internal sealed class FailingProtector : ISecretProtector
{
    public byte[] Protect(byte[] plain) => throw new CryptographicException();

    public byte[] Unprotect(byte[] sealedData) => throw new CryptographicException();
}
