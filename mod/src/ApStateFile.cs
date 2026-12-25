// Reads and writes a slot's .state file so that a crash or power cut during a save never loses it.
using System.IO;
using System.Text;

public static class ApStateFile
{
    const string EndMark = "end=1";   // last line: a file without it was cut off while being written

    // The new content goes to .tmp first; the previous file stays as .bak.
    public static void Write(string path, string content)
    {
        string tmp = path + ".tmp", bak = path + ".bak";
        byte[] data = new UTF8Encoding(false).GetBytes(content + EndMark + "\n");
        using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
        {
            fs.Write(data, 0, data.Length);
            fs.Flush();
        }
        if (File.Exists(path))
        {
            if (File.Exists(bak)) File.Delete(bak);
            File.Move(path, bak);
        }
        File.Move(tmp, path);
    }

    // The lines of the newest complete copy; null when the slot has no state yet.
    public static string[] Read(string path)
    {
        string tmp = path + ".tmp", bak = path + ".bak";
        bool main = File.Exists(path), temp = File.Exists(tmp);
        if (!main && !temp) return null;   // new slot, or the player deleted the file
        string[] lines = main ? File.ReadAllLines(path) : null;
        if (IsComplete(lines)) return lines;
        if (temp)
        {
            string[] t = File.ReadAllLines(tmp);
            if (IsComplete(t)) return t;
        }
        if (File.Exists(bak))
        {
            string[] b = File.ReadAllLines(bak);
            if (IsComplete(b)) return b;
        }
        return lines;   // damaged, but better than nothing
    }

    static bool IsComplete(string[] lines)
    {
        if (lines == null || lines.Length == 0) return false;
        string last = lines[lines.Length - 1];
        return last == EndMark || last.StartsWith("stats=");   // up to 0.9.0 the stats line was the last one
    }
}
