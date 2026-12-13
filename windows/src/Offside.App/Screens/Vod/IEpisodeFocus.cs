namespace Offside.App.Screens.Vod;

/// <summary>
/// O detalhe da série que, ao voltar do player, põe o foco no último episódio visto. Pode ser
/// outro, depois do episódio seguinte ter começado sozinho.
/// </summary>
public interface IEpisodeFocus
{
    long? FocusEpisodeId { get; set; }
}
