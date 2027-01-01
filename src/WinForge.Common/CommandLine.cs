using System.Text;

namespace WinForge.Common;

public static class CommandLine
{
    /// <summary>Splits a command line as Windows does for programs: spaces separate, quotes keep together.</summary>
    public static string[] Split(string commandLine)
    {
        var parts = new List<string>();
        var current = new StringBuilder();
        bool isQuoted = false, hasPart = false;
        foreach (var c in commandLine)
        {
            if (c == '"')
            {
                isQuoted = !isQuoted;
                hasPart = true;
            }
            else if (char.IsWhiteSpace(c) && !isQuoted)
            {
                if (hasPart) parts.Add(current.ToString());
                current.Clear();
                hasPart = false;
            }
            else
            {
                current.Append(c);
                hasPart = true;
            }
        }
        if (hasPart) parts.Add(current.ToString());
        return parts.ToArray();
    }
}
