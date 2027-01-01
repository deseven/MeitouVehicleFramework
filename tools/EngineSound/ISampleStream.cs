namespace Meitou.Game.Audio;

/// <summary>
/// The game's interface of a sound made as it plays, declared here again so that the voices compile without the game.
/// </summary>
public interface ISampleStream
{
    void Read(Span<float> buffer);
}
