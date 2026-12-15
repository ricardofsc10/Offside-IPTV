namespace Offside.Core.Epg;

/// <summary>A última importação do guia. Guarda só um resumo do endereço, porque o endereço pode ter credenciais.</summary>
public sealed record EpgInfo(long ImportedAt, string SourceKey, int Channels, int Programs, int Linked);
