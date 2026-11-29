namespace Jukebox.Launcher.Updates;

public interface IUpdateStateStore
{
    UpdateState Current { get; }

    void Save(UpdateState state);
}
