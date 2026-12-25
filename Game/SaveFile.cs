using System;
using System.IO;
using Godot;

/// <summary>The one file a game keeps its quick save in.</summary>
public static class SaveFile
{
    public static bool Exists(string path) => Godot.FileAccess.FileExists(path);

    /// <summary>
    /// Writes a save and tells whether it worked. It is written beside the old one first: if the disk is full or the game is
    /// killed meanwhile, the old one is still there.
    /// </summary>
    /// <param name="path">As Godot names it, like user://heist.save.</param>
    public static bool Write(string path, Action<Stream> save)
    {
        string there = ProjectSettings.GlobalizePath(path), beside = there + ".new";
        try
        {
            using (var file = File.Create(beside)) save(file);
            File.Move(beside, there, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"Not saved to {there}: {e.Message}");
            return false;
        }
    }
}
