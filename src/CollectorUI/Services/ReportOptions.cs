namespace CollectorUI.Services;

/// <summary>Extra ReportGenerator outputs to produce next to the HTML report.</summary>
public sealed record ReportOptions(bool IncludeMarkdownSummary = false, bool IncludeBadges = false)
{
    public static ReportOptions Default { get; } = new();

    public string ReportTypes
    {
        get
        {
            var types = new List<string> { "Html" };
            if (IncludeMarkdownSummary)
            {
                types.Add("MarkdownSummaryGithub");
            }

            if (IncludeBadges)
            {
                types.Add("Badges");
            }

            return string.Join(';', types);
        }
    }
}
