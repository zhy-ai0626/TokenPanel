global using static TokenPanel.Speech;
using System.Globalization;

namespace TokenPanel;

// The interface speaks Chinese or English. Both texts stand side by side where they are used, so neither can go missing.

public enum Language { System, Zh, En }

public static class Speech
{
    /// Set on the main thread only; texts are made there too.
    public static bool English;
    public static CultureInfo Culture => CultureInfo.GetCultureInfo(English ? "en-US" : "zh-CN");

    public static string L(string zh, string en) => English ? en : zh;

    public static string Name(this Language l) => l switch
    {
        Language.System => L("跟随系统", "Same as system"),
        Language.Zh => "简体中文",
        _ => "English"
    };

    /// `system` is the display language of Windows, such as "zh-CN".
    public static bool IsEnglish(this Language l, string system) => l switch
    {
        Language.System => !system.StartsWith("zh", StringComparison.OrdinalIgnoreCase),
        Language.Zh => false,
        _ => true
    };
}

/// A text that is made in one place and shown later, perhaps after the language has changed.
public sealed record Words(string Zh, string En)
{
    public string Text => L(Zh, En);
    /// An error's own text; other errors come from Windows, in the system's language.
    public static Words Of(Exception e) => e is SpokenException s ? s.Words : new(e.Message, e.Message);
    public static Words operator +(Words a, Words b) => new(a.Zh + b.Zh, a.En + b.En);
    public override string ToString() => Text;
}

public class SpokenException(Words words) : Exception(words.En)
{
    public Words Words { get; } = words;
    public override string Message => Words.Text;
}
