using System.ComponentModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Threads;

/// <summary>
/// The workflow strip (DQ-189). Measures each part as drawn and asks <see cref="WorkflowStripFit"/> whether the loop's
/// sentence fits and how wide the pills' box may be; keeps the current pill in view as the pills scroll, and shows a
/// fade at an edge with more past it.
/// </summary>
public sealed partial class WorkflowStripView : ContentView
{
    private WorkflowStripViewModel? _strip;
    private bool _fitQueued;
    private double _sentenceWidth;

    public WorkflowStripView()
    {
        InitializeComponent();
        PillsScroll.Scrolled += (_, _) => ShowFades();
        Pills.SizeChanged += (_, _) => QueueFit();
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (_strip is not null)
        {
            _strip.PropertyChanged -= OnStripChanged;
        }

        _strip = BindingContext as WorkflowStripViewModel;
        _sentenceWidth = 0;
        if (_strip is not null)
        {
            _strip.PropertyChanged += OnStripChanged;
        }

        QueueFit();
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        Fit();
    }

    private void OnStripChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(WorkflowStripViewModel.Pills) or nameof(WorkflowStripViewModel.LoopSentence)
            or nameof(WorkflowStripViewModel.RoundText) or nameof(WorkflowStripViewModel.HasReport))
        {
            if (args.PropertyName == nameof(WorkflowStripViewModel.LoopSentence))
            {
                _sentenceWidth = 0;
            }

            QueueFit();
        }
    }

    private void QueueFit()
    {
        if (_fitQueued)
        {
            return;
        }

        _fitQueued = true;
        Dispatcher.Dispatch(() =>
        {
            _fitQueued = false;
            Fit();
        });
    }

    private void Fit()
    {
        if (_strip is not { IsShown: true } strip || Handler is null || Width <= 0)
        {
            return;
        }

        double pills = Natural(Pills);
        if (strip.HasLoop && strip.ShowsLoopSentence)
        {
            _sentenceWidth = Natural(Sentence);
        }

        StripWidths widths = new(
            Label: Natural(WorkflowLabel),
            Pills: pills,
            Sentence: strip.HasLoop ? _sentenceWidth : 0,
            Round: strip.HasRound ? Natural(RoundLabel) : 0,
            Switch: Natural(Switch),
            Report: strip.HasReport ? Natural(ReportButton) : 0);
        StripFitResult fit = WorkflowStripFit.Choose(widths, Width - Row.Padding.HorizontalThickness);
        strip.ShowsLoopSentence = fit.ShowsSentence;
        double box = fit.PillsWidth < pills ? fit.PillsWidth : -1;
        if (PillsBox.WidthRequest != box)
        {
            PillsBox.WidthRequest = box;
        }

        // A sideways scroll view on GTK asks for more height than its content (room for a scroll bar it never shows):
        // the box is as tall as the pills.
        double height = ((IView)Pills).Measure(double.PositiveInfinity, double.PositiveInfinity).Height;
        if (height > 0 && PillsScroll.HeightRequest != height)
        {
            PillsScroll.HeightRequest = height;
        }

        Dispatcher.Dispatch(KeepCurrentInView);
    }

    // DQ-189: the pill the workflow is at stays in view.
    private void KeepCurrentInView()
    {
        if (_strip is not { CurrentPillIndex: >= 0 } strip || strip.CurrentPillIndex >= Pills.Children.Count
            || Pills.Children[strip.CurrentPillIndex] is not VisualElement current)
        {
            ShowFades();
            return;
        }

        double viewport = PillsScroll.Width;
        double left = current.X;
        double right = current.X + current.Width;
        double target = PillsScroll.ScrollX;
        if (right > target + viewport - Metrics.WorkflowStrip.FadeWidth)
        {
            target = right - viewport + Metrics.WorkflowStrip.FadeWidth;
        }

        if (left < target + Metrics.WorkflowStrip.FadeWidth)
        {
            target = left - Metrics.WorkflowStrip.FadeWidth;
        }

        target = Math.Clamp(target, 0, Math.Max(0, Pills.Width - viewport));
        if (Math.Abs(target - PillsScroll.ScrollX) > 0.5)
        {
            _ = PillsScroll.ScrollToAsync(target, 0, animated: false);
        }

        ShowFades();
    }

    private void ShowFades()
    {
        double more = Pills.Width - PillsScroll.Width;
        LeftFade.IsVisible = more > 0.5 && PillsScroll.ScrollX > 0.5;
        RightFade.IsVisible = more > 0.5 && PillsScroll.ScrollX < more - 0.5;
    }

    // A part's width as drawn, without the gap before it, which the fit counts itself.
    private static double Natural(View view) =>
        Math.Max(0, ((IView)view).Measure(double.PositiveInfinity, double.PositiveInfinity).Width - view.Margin.HorizontalThickness);
}
