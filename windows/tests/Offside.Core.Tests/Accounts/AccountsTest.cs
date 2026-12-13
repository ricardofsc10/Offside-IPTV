using Offside.Core.Accounts;

namespace Offside.Core.Tests.Accounts;

public sealed class AccountsTest
{
    private static Account NewAccount(string id) => new(
        Id: id,
        Name: $"Conta {id}",
        Server: "http://example.test:8080",
        Username: "test",
        Password: "test",
        DatabaseName: AccountRules.DatabaseName(id));

    [Fact]
    public void ONomePorOmissaoEOAnfitriaoDoServidor()
    {
        Assert.Equal("example.test", AccountRules.DefaultName("http://example.test:8080"));
        Assert.Equal("example.test", AccountRules.DisplayName("  ", "http://example.test:8080/sub"));
        Assert.Equal("Casa", AccountRules.DisplayName(" Casa ", "http://example.test"));
    }

    [Fact]
    public void UmServidorSemEsquemaTambemDaNome()
    {
        Assert.Equal("example.test", AccountRules.DefaultName("example.test:8080/sub"));
    }

    [Fact]
    public void CadaContaTemASuaBaseDeDados()
    {
        Assert.Equal("library-a.db", AccountRules.DatabaseName("a"));
        var account = new Account("b", "Conta", "http://example.test", "test", "test");
        Assert.Equal("library-b.db", account.DatabaseName);
    }

    [Fact]
    public void AcrescentarUmaContaTornaAAtiva()
    {
        var list = AccountRules.UpsertAndActivate(new AccountList([NewAccount("a")], "a"), NewAccount("b"));
        Assert.Equal(new[] { "a", "b" }, list.Accounts.Select(a => a.Id));
        Assert.Equal("b", list.Active?.Id);
    }

    [Fact]
    public void SubstituirUmaContaMantemAPosicao()
    {
        var list = new AccountList([NewAccount("a"), NewAccount("b")], "a");
        var replaced = AccountRules.UpsertAndActivate(list, NewAccount("a") with { Name = "Nova" });
        Assert.Equal(new[] { "a", "b" }, replaced.Accounts.Select(a => a.Id));
        Assert.Equal("Nova", replaced.Accounts[0].Name);
    }

    [Fact]
    public void EditarUmaContaMantemAPosicaoEAAtiva()
    {
        var list = new AccountList([NewAccount("a"), NewAccount("b")], "a");
        var updated = AccountRules.Update(list, NewAccount("b") with { Name = "Nova" });
        Assert.Equal(new[] { "a", "b" }, updated.Accounts.Select(a => a.Id));
        Assert.Equal("Nova", updated.Accounts[1].Name);
        Assert.Equal("a", updated.Active?.Id);
    }

    [Fact]
    public void AtivarUmaContaDesconhecidaNaoMudaNada()
    {
        var list = new AccountList([NewAccount("a")], "a");
        Assert.Equal(list, AccountRules.Activate(list, "x"));
        Assert.Equal("b", AccountRules.Activate(new AccountList([NewAccount("a"), NewAccount("b")], "a"), "b").ActiveId);
    }

    [Fact]
    public void RemoverAContaAtivaAtivaAPrimeiraQueSobra()
    {
        var list = new AccountList([NewAccount("a"), NewAccount("b"), NewAccount("c")], "b");
        var removed = AccountRules.Remove(list, "b");
        Assert.Equal(new[] { "a", "c" }, removed.Accounts.Select(a => a.Id));
        Assert.Equal("a", removed.ActiveId);
    }

    [Fact]
    public void RemoverOutraContaMantemAAtiva()
    {
        var removed = AccountRules.Remove(new AccountList([NewAccount("a"), NewAccount("b")], "b"), "a");
        Assert.Equal("b", removed.ActiveId);
    }

    [Fact]
    public void RemoverAUltimaContaNaoDeixaNenhumaAtiva()
    {
        var removed = AccountRules.Remove(new AccountList([NewAccount("a")], "a"), "a");
        Assert.Empty(removed.Accounts);
        Assert.Null(removed.Active);
    }

    [Fact]
    public void SemAtivaValidaUsaAPrimeira()
    {
        Assert.Equal("a", new AccountList([NewAccount("a"), NewAccount("b")], "x").Active?.Id);
        Assert.Null(new AccountList().Active);
    }

    [Fact]
    public void ToStringNuncaMostraCredenciais()
    {
        var text = NewAccount("a").ToString() + new AccountList([NewAccount("a")], "a").ToString();
        Assert.False(text.Contains("password", StringComparison.OrdinalIgnoreCase) || text.Contains("test", StringComparison.Ordinal));
    }
}
