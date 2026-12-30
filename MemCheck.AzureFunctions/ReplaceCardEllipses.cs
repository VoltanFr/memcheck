using System;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using MemCheck.Application.Searching;
using MemCheck.Application.Users;
using MemCheck.Database;
using MemCheck.Domain;
using Microsoft.ApplicationInsights;
using Microsoft.Azure.Functions.Worker;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MemCheck.AzureFunctions;

/// <summary>
/// Periodically replaces exactly three periods (...) at the end of a line or field with a single ellipsis (…, U+2026) in cards visible to the bot.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><term>Typography</term><description>Unicode provides a dedicated character for the horizontal ellipsis.</description></item>
/// <item><term>Appearance</term><description>Type designers can adjust the spacing, size and position of the three dots for a more balanced result.</description></item>
/// <item><term>Line wrapping</term><description>The dots stay together even when CSS allows line breaks between individual characters.</description></item>
/// <item><term>Editing</term><description>Users can move the cursor past the ellipsis in one step, delete it with one keystroke or select it as a single unit.</description></item>
/// <item><term>Meaning</term><description>The character explicitly marks an ellipsis, removing the ambiguity of three independent punctuation marks.</description></item>
/// <item><term>Text processing</term><description>Regular expressions and other automated tools can identify an ellipsis unambiguously by matching a single character.</description></item>
/// <item><term>Length limits</term><description>An ellipsis occupies one UTF-16 code unit compared with three for consecutive periods, saving space in length-limited fields.</description></item>
/// </list>
/// </remarks>
public sealed class ReplaceCardEllipses : AbstractMemCheckAzureFunction
{
    public ReplaceCardEllipses(TelemetryClient telemetryClient, MemCheckDbContext memCheckDbContext, MemCheckUserManager userManager, ILogger<ReplaceCardEllipses> logger)
        : base(telemetryClient, memCheckDbContext, userManager, logger)
    {
    }
    [Function(nameof(ReplaceCardEllipses))]
    public async Task Run([TimerTrigger(Constants.Cron_ReplaceCardEllipses)] TimerInfo timer, FunctionContext context)
    {
        await RunAsync(timer, context);
    }
    protected override async Task<RunResult> RunAndCreateReportMailMainPartAsync(string defaultMailSubject)
    {
        var replacer = new ReplaceTextInAllVisibleCards(NewCallContext());
        var result = await replacer.RunAsync(new EllipsesReplacementRequest(BotUserId, maxModifiedCardCount: 100));
        var count = result.ChangedCardGuids.Length;
        var report = new StringBuilder()
            .Append(CultureInfo.InvariantCulture, $"<p>Cards updated with typographic ellipses: {count}</p>");

        report.AppendChangedCardLinks(result.ChangedCardGuids);
        return new RunResult($"{defaultMailSubject} ({count})", report);
    }
}

public sealed record EllipsesReplacementRequest : ReplaceTextInAllVisibleCards.Request
{
    public EllipsesReplacementRequest(Guid userId, int maxModifiedCardCount) : base(userId, "...", "…", "Replace three consecutive dots with an ellipsis", maxModifiedCardCount)
    {
    }
    protected override string Replace(string text) => Regex.Replace(text, @"(?<!\.)\.{3}(?=\r?\n|\z)", ReplacementText);
    protected override IQueryable<Card> FilterMatches(IQueryable<Card> cards)
    {
        // Pad both boundaries and normalize CRLF only for SQL selection. [^.] excludes longer runs.
        const string pattern = "%[^.]...\n%";
        return cards.Where(card =>
            EF.Functions.Like(" " + card.FrontSide.Replace("\r\n", "\n") + "\n", pattern)
            || EF.Functions.Like(" " + card.BackSide.Replace("\r\n", "\n") + "\n", pattern)
            || EF.Functions.Like(" " + card.AdditionalInfo.Replace("\r\n", "\n") + "\n", pattern)
            || EF.Functions.Like(" " + card.References.Replace("\r\n", "\n") + "\n", pattern));
    }
    protected override IQueryable<Card> FilterValidFronts(IQueryable<Card> matches, int minFrontSideLength)
    {
        // With a three-character minimum, only "..." and a single non-dot followed by "..." can become too short.
        return matches.Where(card => card.FrontSide.Length >= minFrontSideLength + 2 || !card.FrontSide.EndsWith("...") || card.FrontSide.EndsWith("...."));
    }
}
