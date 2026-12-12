using System.Text;

namespace ControlDeck.Core.Storage;

/// <summary>
/// Writes a settings file so that a crash or power cut in the middle leaves
/// the old file or the new one, never an empty one: the text goes to a second
/// file, is flushed to the drive, and only then takes the first one's name.
/// </summary>
public static class SettingsFile
{
    public static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var next = path + ".new";
        using (var stream = new FileStream(next, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(Encoding.UTF8.GetBytes(text));
            stream.Flush(flushToDisk: true);
        }

        File.Move(next, path, overwrite: true);
    }
}
