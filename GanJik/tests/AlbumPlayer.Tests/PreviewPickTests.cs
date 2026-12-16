using System;
using System.Collections;
using System.Collections.Generic;
using AlbumPlayer.Core;
using Xunit;

namespace AlbumPlayer.Tests;

public class PreviewPickTests
{
    private const double HourDuration = 3_600_000;
    private const double HourTrackLeft = 15;
    private const double HourTrackWidth = 918;
    private const double Step = 1_000;

    private static double TimeAt(double x, double trackLeft, double trackWidth, double durationMs)
        => Math.Clamp((x - trackLeft) / trackWidth, 0, 1) * durationMs;

    private static void AssertNearest(double expected, double? actual)
    {
        Assert.NotNull(actual);
        Assert.Equal(expected, actual.Value);
    }

    [Theory]
    [InlineData(0, 1_000, 0)]
    [InlineData(999, 1_000, 0)]
    [InlineData(1_000, 1_000, 1_000)]
    [InlineData(2_499, 1_000, 2_000)]
    [InlineData(2_500, 1_000, 2_000)]
    [InlineData(2_999.9, 1_000, 2_000)]
    public void Bucket_MapsToSceneStepStart(double ms, double stepMs, double expected)
    {
        Assert.Equal(expected, PreviewPick.Bucket(ms, stepMs, 10_000));
    }

    [Fact]
    public void Bucket_ClampsToDurationMinusOneAndBelowZero()
    {
        Assert.Equal(0d, PreviewPick.Bucket(-500, 1_000, 10_000));
        Assert.Equal(0d, PreviewPick.Bucket(-0.001, 1_000, 10_000));
        Assert.Equal(9_000d, PreviewPick.Bucket(9_999, 1_000, 10_000));
        Assert.Equal(9_000d, PreviewPick.Bucket(50_000, 1_000, 10_000));
        Assert.Equal(4_000d, PreviewPick.Bucket(50_000, 1_000, 5_000));
    }

    [Fact]
    public void Bucket_ZeroOrNegativeDurationReturnsZero()
    {
        Assert.Equal(0d, PreviewPick.Bucket(500, 1_000, 0));
        Assert.Equal(0d, PreviewPick.Bucket(500, 1_000, -100));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Bucket_NonPositiveStepUsesOneMillisecond(double stepMs)
    {
        Assert.Equal(5d, PreviewPick.Bucket(5.7, stepMs, 10_000));
        Assert.Equal(0d, PreviewPick.Bucket(0.9, stepMs, 10_000));
    }

    [Fact]
    public void Better_NothingShownAlwaysWins()
    {
        Assert.True(PreviewPick.Better(50_000, false, null, false, 10_000));
        Assert.True(PreviewPick.Better(10_000, true, null, true, 10_000));
    }

    [Fact]
    public void Better_DirectionReversalRejectsLateFartherResult()
    {
        Assert.False(PreviewPick.Better(20_000, false, 10_000, false, 9_000));
        Assert.True(PreviewPick.Better(9_000, false, 10_000, false, 9_000));
    }

    [Fact]
    public void Better_MovingOnAcceptsCloserResult()
    {
        Assert.True(PreviewPick.Better(20_000, false, 10_000, false, 30_000));
    }

    [Fact]
    public void Better_CloserCandidateWins()
    {
        Assert.True(PreviewPick.Better(18_000, false, 10_000, false, 20_000));
    }

    [Fact]
    public void Better_FartherCandidateDoesNotWin()
    {
        Assert.False(PreviewPick.Better(5_000, false, 10_000, false, 20_000));
    }

    [Fact]
    public void Better_EqualDistanceDoesNotReplace()
    {
        Assert.False(PreviewPick.Better(30_000, false, 10_000, false, 20_000));
        Assert.False(PreviewPick.Better(10_000, false, 30_000, false, 20_000));
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, false)]
    public void Better_SameBucketPreciseUpgrade(bool candidatePrecise, bool shownPrecise, bool expected)
    {
        Assert.Equal(expected, PreviewPick.Better(10_000, candidatePrecise, 10_000, shownPrecise, 12_345));
    }

    [Fact]
    public void Nearest_NothingShownRespectsMaxDistance()
    {
        double[] kept = { 9_000, 10_000, 30_000 };

        AssertNearest(10_000, PreviewPick.Nearest(kept, 10_000, null, false, 500));
        AssertNearest(10_000, PreviewPick.Nearest(kept, 10_000, null, false, 0));
        Assert.Null(PreviewPick.Nearest(kept, 20_000, null, false, 500));
    }

    [Fact]
    public void Nearest_SomethingShownIgnoresMaxDistance()
    {
        AssertNearest(20_000, PreviewPick.Nearest(new double[] { 20_000 }, 30_000, 10_000, false, 1_000));
    }

    [Fact]
    public void Nearest_OnlyReturnsCandidatesBetterThanShown()
    {
        Assert.Null(PreviewPick.Nearest(new double[] { 5_000, 30_000 }, 20_000, 10_000, false, 100_000));
        AssertNearest(15_000, PreviewPick.Nearest(new double[] { 5_000, 9_000, 15_000, 30_000 }, 20_000, 10_000, false, 100_000));
    }

    [Fact]
    public void Nearest_DoesNotUpgradeSameBucketWithImpreciseCandidate()
    {
        Assert.Null(PreviewPick.Nearest(new double[] { 10_000 }, 12_345, 10_000, false, 100_000));
        Assert.Null(PreviewPick.Nearest(new double[] { 10_000 }, 12_345, 10_000, true, 100_000));
    }

    [Fact]
    public void Nearest_TiesChooseEarlierTime()
    {
        AssertNearest(10_000, PreviewPick.Nearest(new double[] { 30_000, 10_000 }, 20_000, null, false, 20_000));
        AssertNearest(10_000, PreviewPick.Nearest(new double[] { 30_000, 10_000 }, 20_000, 50_000, false, 1_000));
    }

    [Fact]
    public void Nearest_EnumeratesKeptOnce()
    {
        var source = new CountingEnumerable(10_000, 20_000, 30_000);

        double? result = PreviewPick.Nearest(source, 20_000, null, false, 100_000);

        AssertNearest(20_000, result);
        Assert.Equal(1, source.Enumerations);
    }

    [Fact]
    public void SnapToPixel_OneHourVideoReturnsReachableBucket()
    {
        const double ms = 1_234_567.89;
        double roundedX = Math.Round(
            HourTrackLeft + Math.Clamp(ms / HourDuration, 0, 1) * HourTrackWidth);
        double expected = PreviewPick.Bucket(
            TimeAt(roundedX, HourTrackLeft, HourTrackWidth, HourDuration),
            Step,
            HourDuration);

        double actual = PreviewPick.SnapToPixel(
            ms,
            HourTrackLeft,
            HourTrackWidth,
            HourDuration,
            Step);

        Assert.Equal(expected, actual);
        Assert.Equal(1_235_000d, actual);
        Assert.NotEqual(PreviewPick.Bucket(ms, Step, HourDuration), actual);
    }

    [Theory]
    [InlineData(-5_000)]
    [InlineData(4_000_000)]
    public void SnapToPixel_ClampsOutOfRangeTimesToReachableBucket(double ms)
    {
        double roundedX = Math.Round(
            HourTrackLeft + Math.Clamp(ms / HourDuration, 0, 1) * HourTrackWidth);
        double expected = PreviewPick.Bucket(
            TimeAt(roundedX, HourTrackLeft, HourTrackWidth, HourDuration),
            Step,
            HourDuration);

        Assert.Equal(expected, PreviewPick.SnapToPixel(ms, HourTrackLeft, HourTrackWidth, HourDuration, Step));
    }

    [Fact]
    public void SnapToPixel_SixtySecondVideoReturnsPlainBucket()
    {
        const double duration = 60_000;
        const double left = 10;
        const double width = 600;
        const double ms = 12_345;

        double actual = PreviewPick.SnapToPixel(ms, left, width, duration, Step);

        Assert.Equal(PreviewPick.Bucket(ms, Step, duration), actual);
        Assert.Equal(12_000d, actual);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    public void SnapToPixel_NonPositiveTrackWidthFallsBackToBucket(double trackWidth)
    {
        Assert.Equal(2_000d, PreviewPick.SnapToPixel(2_500, 15, trackWidth, 60_000, Step));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void SnapToPixel_NonPositiveDurationFallsBackToBucket(double durationMs)
    {
        Assert.Equal(0d, PreviewPick.SnapToPixel(2_500, 15, 600, durationMs, Step));
    }

    private sealed class CountingEnumerable : IEnumerable<double>
    {
        private readonly double[] _values;

        public CountingEnumerable(params double[] values)
        {
            _values = values;
        }

        public int Enumerations { get; private set; }

        public IEnumerator<double> GetEnumerator()
        {
            Enumerations++;
            foreach (double value in _values)
            {
                yield return value;
            }
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }
    }
}
