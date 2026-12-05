namespace SofaKeys.Input
{
    /// <summary>
    /// One box in the suggestion bar. <see cref="Text"/> is exactly what picking it types (before the space).
    /// <see cref="BoldLength"/> characters at the start show in bold (the letters already typed).
    /// </summary>
    internal sealed record Suggestion(string Text, int BoldLength = 0, bool IsPhrase = false);
}
