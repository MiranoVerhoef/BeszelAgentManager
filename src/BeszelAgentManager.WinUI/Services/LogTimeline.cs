using System.Globalization;

namespace BeszelAgentManager.WinUI.Services;

// Read-only presentation: never copy privileged service events into a writable UI log.
internal static class LogTimeline
{
    public static string Merge(IEnumerable<(string Source, string Content)> sources, int maxEntries = 500)
    {
        var entries = new List<(DateTime Time, string Text)>();
        foreach (var (source, content) in sources)
        {
            DateTime time = DateTime.MinValue;
            var lines = new List<string>();
            foreach (var line in content.Replace("\r\n", "\n").TrimEnd('\n').Split('\n'))
            {
                if (line.Length >= 19 && DateTime.TryParseExact(line[..19],
                    ["yyyy/MM/dd HH:mm:ss", "yyyy-MM-dd HH:mm:ss"], CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var stamp))
                {
                    Flush();
                    time = stamp;
                    lines.Add($"{line[..19]} [{source}]{line[19..]}");
                }
                else if (line.Length != 0 || lines.Count != 0)
                    lines.Add(line);
            }
            Flush();

            void Flush()
            {
                if (lines.Count == 0) return;
                entries.Add((time, string.Join(Environment.NewLine, lines)));
                lines.Clear();
            }
        }

        return string.Join(Environment.NewLine, entries.OrderBy(entry => entry.Time)
            .TakeLast(maxEntries).Select(entry => entry.Text));
    }
}
