using Offside.Core.Library;

namespace Offside.App.Screens.Live;

/// <summary>
/// Um ecrã de canais que, ao voltar do player, põe o foco no último canal visto (o focusChannel
/// da app Android). O player escreve-o antes de sair.
/// </summary>
public interface IChannelFocus
{
    ChannelRow? FocusChannel { get; set; }
}
