namespace Matinee.App.Platform;

/// <summary>Keeps the PC and the screen from sleeping while a video plays. Called on the UI thread only.</summary>
public interface IKeepAwake
{
    void Set(bool awake);

    /// <summary>Someone is here: the screen's timer starts again, once. Windows doesn't see a gamepad being used.</summary>
    void Touch();
}
