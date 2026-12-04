using Avalonia.Media;
using GitDock.Core;

namespace GitDock.App.ViewModels;

/// <summary>One box of the pipeline board as the window shows it.</summary>
public sealed class StageItem
{
    public StageItem(PipelineStage stage)
    {
        Name = stage.Name;
        Big = stage.Big;
        Sub = stage.Sub;
        Brush = stage.Tone switch
        {
            StageTone.Good => Brushes.SeaGreen,
            StageTone.Warning => Brushes.DarkOrange,
            StageTone.Bad => Brushes.Firebrick,
            _ => Brushes.Gray,
        };
    }

    public string Name { get; }
    public string Big { get; }
    public string Sub { get; }
    public IBrush Brush { get; }
}
