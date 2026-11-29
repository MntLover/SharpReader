using Xunit;

namespace Libzora.Mobile.Tests;

public sealed class ReaderScrollPhysicsTests
{
    [Theory]
    [InlineData(-200, 320)]
    [InlineData(-1600, 2560)]
    [InlineData(3200, -5120)]
    [InlineData(-9000, 8000)]
    public void ReleaseUsesTheFingerVelocityAndReadingDirection(double finger, double expected) =>
        Assert.Equal(expected, MobileReaderScrollPhysics.ReleaseVelocity(finger, 0), 8);

    [Theory]
    [InlineData(50, 50)]
    [InlineData(170, 170)]
    [InlineData(-50, -50)]
    [InlineData(0.125, 0.125)]
    public void HeldFingerDisplacementIsExactlyOneToOne(double finger, double pixels) =>
        Assert.Equal(pixels, MobileReaderScrollPhysics.ScaleDragDelta(finger), 8);

    [Theory]
    [InlineData(0.25)]
    [InlineData(1)]
    [InlineData(5)]
    public void RecognitionSlopAndSmallIncrementsNeverLoseFingerDistance(double increment)
    {
        const double start = 600;
        var previous = start - 8;
        var current = start - 12;
        var distance = MobileReaderScrollPhysics.DragDistance(start, previous, current, alreadyDragging: false);
        for (var index = 0; index < 80; index++)
        {
            previous = current;
            current -= increment;
            distance += MobileReaderScrollPhysics.DragDistance(start, previous, current, alreadyDragging: true);
        }
        // Reverse direction without restarting the original touch anchor.
        distance += MobileReaderScrollPhysics.DragDistance(start, current, current + 20, alreadyDragging: true);
        Assert.Equal(start - (current + 20), distance, 8);
    }

    [Fact]
    public void ReleaseTravelsFartherAndFasterWithoutAmplifyingHeldMotion()
    {
        Assert.Equal(170, MobileReaderScrollPhysics.ScaleDragDelta(170));
        var release = MobileReaderScrollPhysics.ReleaseVelocity(-1600, 0);
        var newMotion = MobileReaderScrollPhysics.Advance(release, 1);
        var oldMotion = MobileReaderScrollPhysics.Advance(2000, 1, prose: false);
        Assert.True(newMotion.Distance > oldMotion.Distance * 1.8);
        Assert.True(newMotion.Velocity > oldMotion.Velocity);
    }

    [Fact]
    public void MangaDecelerationRetainsItsOriginalCurve()
    {
        var step = MobileReaderScrollPhysics.Advance(2000, 0.5, prose: false);
        Assert.Equal(2000 * Math.Exp(-4.3 * 0.5), step.Velocity, 8);
    }

    [Fact]
    public void MangaCanKeepItsExistingUnamplifiedVelocity() =>
        Assert.Equal(200, MobileReaderScrollPhysics.ReleaseVelocity(-200, 0, amplifyDrag: false));

    [Theory]
    [InlineData(0.12)]
    [InlineData(0.2)]
    [InlineData(1)]
    public void HoldingTheFingerStopsOldFlickInertia(double idleSeconds) =>
        Assert.Equal(0, MobileReaderScrollPhysics.ReleaseVelocity(-1800, idleSeconds));

    [Fact]
    public void FastFlicksTravelFartherThanSlowFlicks()
    {
        var slow = MobileReaderScrollPhysics.Advance(300, 0.3);
        var fast = MobileReaderScrollPhysics.Advance(2400, 0.3);
        Assert.Equal(slow.Distance * 8, fast.Distance, 8);
        Assert.True(fast.Distance > slow.Distance);
    }

    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(120)]
    public void CoastingIsIndependentOfFrameRate(int framesPerSecond)
    {
        var distance = 0d;
        var velocity = 2400d;
        for (var index = 0; index < framesPerSecond; index++)
        {
            var step = MobileReaderScrollPhysics.Advance(velocity, 1d / framesPerSecond);
            distance += step.Distance;
            velocity = step.Velocity;
        }
        var elapsed = MobileReaderScrollPhysics.Advance(2400, 1);
        Assert.Equal(elapsed.Distance, distance, 8);
        Assert.Equal(elapsed.Velocity, velocity, 8);
    }

    [Fact]
    public void DelayedFramesPreserveElapsedMotionRatherThanTakingOneFixedStep()
    {
        var delayed = MobileReaderScrollPhysics.Advance(1800, 0.12);
        var first = MobileReaderScrollPhysics.Advance(1800, 0.02);
        var remaining = MobileReaderScrollPhysics.Advance(first.Velocity, 0.1);
        Assert.Equal(delayed.Distance, first.Distance + remaining.Distance, 8);
        Assert.Equal(delayed.Velocity, remaining.Velocity, 8);
    }
}
