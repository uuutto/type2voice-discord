namespace Type2Voice.Presentation;

public sealed record OutputLanguageOption(string Code, string Name);
public static class OutputLanguages
{
    public static IReadOnlyList<OutputLanguageOption> All { get; } = [new("Chinese", "中文"), new("Japanese", "日文"), new("English", "英文")];
}
