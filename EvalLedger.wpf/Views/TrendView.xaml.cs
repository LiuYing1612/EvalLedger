using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using EvalLedger.wpf.Client;
using EvalLedger.wpf.ViewModels;
using static EvalLedger.wpf.Views.Ui;

namespace EvalLedger.wpf.Views;

public partial class TrendView : UserControl
{
    private readonly HomeViewModel model;
    internal TrendView(HomeViewModel model)
    {
        InitializeComponent();
        this.model = model;
        DataContext = model;
        Loaded += (_, _) => { model.PropertyChanged += Changed; Draw(); };
        Unloaded += (_, _) => model.PropertyChanged -= Changed;
        Plot.SizeChanged += (_, _) => Draw();
        SizeChanged += (_, _) =>
        {
            ScoreMetric.Width = LayoutMath.Clamp(ActualWidth * .32, 165, 260);
            PickHint.Visibility = ActualWidth < 480 ? Visibility.Collapsed : Visibility.Visible;
        };
    }
    private void Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(model.Selected))
            Draw();
    }
    private void Draw()
    {
        Plot.Children.Clear();
        double left = 40, right = Plot.ActualWidth - 5, top = 18, bottom = Plot.ActualHeight - 26;
        if (right <= left || bottom <= top || model.Samples.Count == 0)
            return;
        double X(int i) => left + (right - left) * (model.Samples.Count == 1 ? .5 : (double)i / (model.Samples.Count - 1));
        double Y(int n, int d) => bottom - (d == 0 ? 0 : (double)n / d) * (bottom - top);
        void Place(UIElement item, double x, double y)
        {
            Canvas.SetLeft(item, x);
            Canvas.SetTop(item, y);
            Plot.Children.Add(item);
        }
        void Rule(double x1, double y1, double x2, double y2, string color)
        {
            var rule = new Line { X1 = x1, X2 = x2, Y1 = y1, Y2 = y2, StrokeDashArray = new([2, 2]), IsHitTestVisible = false };
            Paint(rule, Shape.StrokeProperty, color);
            Plot.Children.Add(rule);
        }
        for (int g = 0; g <= 100; g += 25)
        {
            double y = Y(g, 100);
            Rule(left, y, right, y, "line");
            var label = Text(g + "%", 11, "muted");
            label.Width = 34;
            label.TextAlignment = TextAlignment.Right;
            label.FontFamily = new FontFamily("Consolas");
            Place(label, 0, y - 7);
        }
        for (int series = 0; series < 2; series++)
        {
            Polyline? path = null;
            for (int i = 0; i < model.Samples.Count; i++)
            {
                var s = model.Samples[i];
                if (series == 0 ? !s.Evaluation.ScoresAvailable || s.Scored == 0 : s.Total == 0)
                {
                    path = null;
                    continue;
                }
                if (path == null)
                {
                    path = new Polyline { StrokeThickness = 2, IsHitTestVisible = false };
                    if (series == 1) path.StrokeDashArray = new([4, 3]);
                    Paint(path, Shape.StrokeProperty, series == 0 ? "plot-score" : "plot-batch");
                    Plot.Children.Add(path);
                }
                path.Points.Add(new Point(X(i), series == 0 ? Y(s.Passed, s.Scored) : Y(s.Finished, s.Total)));
            }
        }
        for (int i = 0; i < model.Samples.Count; i++)
        {
            var s = model.Samples[i];
            double x = X(i);
            if (s == model.Selected)
                Rule(x, top, x, bottom, "muted");
            if (model.Samples.Count * 52 < right || s == model.Selected)
            {
                var label = Text(s.At.ToString("HH:mm"), 11, "muted");
                label.FontFamily = new FontFamily("Consolas");
                Place(label, LayoutMath.Clamp(x - 15, left, right - 30), bottom + 7);
            }
            foreach (bool batch in new[] { true, false })
            {
                if (batch ? s.Total == 0 : !s.Evaluation.ScoresAvailable || s.Scored == 0) continue;
                var dot = new Ellipse { Width = 8, Height = 8, StrokeThickness = 1 };
                Paint(dot, Shape.FillProperty, batch ? "plot-batch" : "plot-score");
                Paint(dot, Shape.StrokeProperty, "surface");
                double y = batch ? Y(s.Finished, s.Total) : Y(s.Passed, s.Scored);
                Place(dot, x - 4, y - 4);
            }
            var hit = Named(new Button { Command = model.SelectPoint, CommandParameter = s, ToolTip = s.At.ToString("yyyy-MM-dd HH:mm:ss"), Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0), Width = 22, MinHeight = 0, Height = bottom - top + 14 }, "选择采集点 " + s.At.ToString("yyyy-MM-dd HH:mm"));
            Place(hit, x - 11, top - 7);
        }
    }
}
