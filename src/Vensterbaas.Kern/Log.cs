namespace Vensterbaas.Kern;

public static class Log
{
    private static readonly object Slot = new();
    public static string Bestand => Path.Combine(Instellingen.Map, "log.txt");

    public static void Schrijf(string regel)
    {
        try
        {
            lock (Slot)
            {
                Directory.CreateDirectory(Instellingen.Map);
                var fi = new FileInfo(Bestand);
                if (fi.Exists && fi.Length > 1_000_000) File.Move(Bestand, Bestand + ".oud", overwrite: true);
                File.AppendAllText(Bestand, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {regel}{Environment.NewLine}");
            }
        }
        catch { /* loggen mag nooit de app laten vallen */ }
    }
}
