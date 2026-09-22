using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CodexUsageCompanion.Usage;
using Xunit;

namespace CodexUsageCompanion.Tests;

public sealed class ResetTimeHoverTextTests
{
    private static readonly TimeZoneInfo China = TimeZoneInfo.CreateCustomTimeZone(
        "China",
        TimeSpan.FromHours(8),
        "China",
        "China");

    [Theory]
    [InlineData("1月1日", "00:05")]
    [InlineData("9月7日", "09:07")]
    [InlineData("12月31日", "23:59")]
    public void TextMix_DoesNotMoveFollowingContent(string date, string time)
    {
        RunSta(() =>
        {
            using var control = new ResetTimeHoverText
            {
                FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"),
                FontSize = 14,
            };
            var snapshot = new UsageSnapshot(
                "Plus",
                50,
                DateTimeOffset.UtcNow,
                1,
                SyncState.Synced,
                DateTimeOffset.UtcNow);
            UsageDisplayModel display = UsageDisplayModel.FromSnapshot(snapshot, TimeZoneInfo.Utc)
                with
                {
                    WeeklyResetText = date,
                    WeeklyResetTimeText = time,
                    IsWeeklyResetKnown = true,
                };
            control.ApplyDisplay(display);
            var after = new TextBlock { Text = "5小时" };
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(control);
            row.Children.Add(after);
            Point? origin = null;
            Size? size = null;
            foreach (double mix in new[] { 0d, .25d, .5d, .75d, 1d })
            {
                control.TimeMix = mix;
                row.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                row.Arrange(new Rect(new Point(), row.DesiredSize));
                Point currentOrigin = after.TranslatePoint(new Point(), row);
                origin ??= currentOrigin;
                size ??= control.RenderSize;
                Assert.Equal(origin.Value, currentOrigin);
                Assert.Equal(size.Value, control.RenderSize);
                var layers = Assert.IsType<Grid>(control.Content);
                Assert.Equal(1 - mix, layers.Children[0].Opacity);
                Assert.Equal(mix, layers.Children[1].Opacity);
                Assert.False(layers.Children[0].IsHitTestVisible);
                Assert.False(layers.Children[1].IsHitTestVisible);
            }

            Assert.False(control.Focusable);
            Assert.False(control.IsTabStop);
        });
    }

    [Fact]
    public void UnknownDisplayAndDispose_ClearPresentation()
    {
        RunSta(() =>
        {
            using var control = new ResetTimeHoverText();
            UsageDisplayModel display = UsageDisplayModel.FromSnapshot(
                new UsageSnapshot(
                    "Plus",
                    50,
                    null,
                    1,
                    SyncState.Synced,
                    DateTimeOffset.UtcNow),
                China);

            control.ApplyDisplay(display);

            var layers = Assert.IsType<Grid>(control.Content);
            Assert.Equal("—", Assert.IsType<TextBlock>(layers.Children[0]).Text);
            Assert.Equal("—", Assert.IsType<TextBlock>(layers.Children[1]).Text);
            Assert.Equal(0, control.TimeMix);

            control.Dispose();
            control.Dispose();
            control.ApplyDisplay(display with
            {
                WeeklyResetText = "9月7日",
                WeeklyResetTimeText = "09:07",
                IsWeeklyResetKnown = true,
            });
            control.SetInteractionEnabled(true);

            Assert.Equal("—", Assert.IsType<TextBlock>(layers.Children[0]).Text);
            Assert.Equal("—", Assert.IsType<TextBlock>(layers.Children[1]).Text);
            Assert.Equal(0, control.TimeMix);
        });
    }

    private static void RunSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception error)
            {
                failure = error;
            }
        })
        {
            IsBackground = true,
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)), "STA assertion timed out.");
        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
