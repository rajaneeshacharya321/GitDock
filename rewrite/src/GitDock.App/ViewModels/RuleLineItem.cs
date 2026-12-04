using GitDock.Core;

namespace GitDock.App.ViewModels;

/// <summary>One line of the Club setup report (rules that are on, were applied, or could not be).</summary>
public sealed class RuleLineItem
{
    public RuleLineItem(RuleLine line)
    {
        Display = line.Kind switch
        {
            RuleKind.Ok => "✓ " + line.Text,
            RuleKind.Fail => "✗ " + line.Text,
            _ => "– " + line.Text,
        };
    }

    public string Display { get; }
}
