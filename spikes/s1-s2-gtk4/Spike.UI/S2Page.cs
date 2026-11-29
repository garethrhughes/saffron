using System.Collections.ObjectModel;
using System.ComponentModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace Spike.UI;

public sealed class Row(int index, string text) : INotifyPropertyChanged
{
    string _text = text;
    public event PropertyChangedEventHandler? PropertyChanged;
    public int Index { get; } = index;

    public string Text
    {
        get => _text;
        set { _text = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Text))); }
    }
}

/// <summary>Counters the head reads: how often a row template is inflated and which rows get measured.</summary>
public static class S2Stats
{
    public static int Inflations;
    public static readonly Dictionary<int, int> MeasuresByRow = [];
    public static readonly List<WeakReference<RowView>> Views = [];

    public static void Reset()
    {
        Inflations = 0;
        MeasuresByRow.Clear();
    }
}

public sealed class RowView : Grid
{
    public Label TextLabel { get; }

    public RowView()
    {
        S2Stats.Inflations++;
        S2Stats.Views.Add(new WeakReference<RowView>(this));
        Padding = new Thickness(24, 7);
        TextLabel = new Label
        {
            FontFamily = "Geist400",
            FontSize = 14,
            LineHeight = 1.6 / TextStyles.NaturalLineHeightEm,
            TextColor = Palette.Get("text-primary"),
            LineBreakMode = LineBreakMode.WordWrap,
        };
        TextLabel.SetBinding(Label.TextProperty, static (Row row) => row.Text);
        Add(TextLabel);
    }

    public Row? Row => BindingContext as Row;

    protected override Size MeasureOverride(double widthConstraint, double heightConstraint)
    {
        int index = Row?.Index ?? -1;
        S2Stats.MeasuresByRow[index] = S2Stats.MeasuresByRow.GetValueOrDefault(index) + 1;
        return base.MeasureOverride(widthConstraint, heightConstraint);
    }
}

/// <summary>Spike S2: 10,000 rows of uneven height in a CollectionView.</summary>
public sealed class S2Page : ContentPage
{
    public const int RowCount = 10_000;
    const string Words = "the provider interface keeps every model call behind one adapter so core never names a vendor and a second provider is a new adapter with the same contract tests ";

    public ObservableCollection<Row> Rows { get; }
    public CollectionView List { get; }

    public S2Page()
    {
        BackgroundColor = Palette.Get("surface");
        var random = new Random(20261130);
        var rows = new List<Row>(RowCount);
        for (int i = 0; i < RowCount; i++)
        {
            int length = random.Next(4) == 0 ? random.Next(300, 900) : random.Next(20, 260);
            rows.Add(new Row(i, $"#{i} " + Fill(length, i)));
        }
        Rows = new ObservableCollection<Row>(rows);
        List = new CollectionView
        {
            ItemsSource = Rows,
            ItemTemplate = new DataTemplate(() => new RowView()),
            SelectionMode = SelectionMode.None,
            ItemsUpdatingScrollMode = ItemsUpdatingScrollMode.KeepLastItemInView,
        };
        var grid = new Grid { ColumnDefinitions = [new ColumnDefinition(304), new ColumnDefinition(GridLength.Star), new ColumnDefinition(420)] };
        grid.Add(List, 1, 0);
        Content = grid;
    }

    public static string Fill(int length, int seed)
    {
        var builder = new System.Text.StringBuilder(length + Words.Length);
        int offset = seed * 7 % Words.Length;
        while (builder.Length < length)
        {
            builder.Append(Words, offset, Words.Length - offset);
            offset = 0;
        }
        return builder.ToString(0, length);
    }
}
