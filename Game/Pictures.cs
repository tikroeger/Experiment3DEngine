using Godot;

/// <summary>Pictures of the screen, for scripts and tools.</summary>
public static class Pictures
{
    /// <summary>
    /// What a viewport shows now. Draws it for that: a window that lies wholly behind others, or on a screen that sleeps, is not drawn by itself on a Mac,
    /// and who waits there for <see cref="RenderingServer.SignalName.FramePostDraw"/> waits until somebody uncovers it.
    /// </summary>
    public static Image Picture(this Viewport viewport)
    {
        RenderingServer.ForceDraw(false);
        return viewport.GetTexture().GetImage();
    }
}
