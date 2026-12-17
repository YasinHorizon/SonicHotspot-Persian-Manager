namespace SonicHotspot.Presentation;

public abstract class PageViewModel : ObservableObject
{
    protected PageViewModel(string key, string title, string icon)
    {
        Key = key; Title = title; Icon = icon;
    }

    public string Key { get; }
    public string Title { get; }
    /// <summary>Segoe MDL2 Assets glyph.</summary>
    public string Icon { get; }

    /// <summary>Called every time the page becomes visible; reload data here.</summary>
    public virtual Task OnShownAsync() => Task.CompletedTask;
}

public static class Fmt
{
    public static string Size(long bytes)
    {
        if (bytes < 1024) return $"{bytes} بایت";
        double v = bytes / 1024.0;
        string[] units = { "کیلوبایت", "مگابایت", "گیگابایت", "ترابایت" };
        int i = 0;
        while (v >= 1024 && i < units.Length - 1) { v /= 1024; i++; }
        return $"{v:0.#} {units[i]}";
    }

    public static string Date(DateTimeOffset d) => d.ToLocalTime().ToString("yyyy/MM/dd HH:mm");
}
