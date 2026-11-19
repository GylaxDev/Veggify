using Microsoft.UI.Xaml.Media;
using Veggify.Rules;

namespace Veggify.ViewModels;

public sealed class CropRow
{
    public CropRow(SuitabilityResult result) => Result = result;
    public SuitabilityResult Result { get; }
    public string Name => Result.Crop.Name;
    public string Subtitle => $"{Result.Crop.LocalName} · {Result.Crop.Category}";
    public string Grade => Result.Grade.ToString();
    public string ScoreText => $"{Result.Score:P0}";
    public Brush GradeBrush => new SolidColorBrush(Palette.GradeColor(Result.Grade));
}
