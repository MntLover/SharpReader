namespace Libzora.Mobile;

/// <summary>Time-based inertia independent of display/input event frequency.</summary>
public static class MobileReaderScrollPhysics
{
    public const double StopVelocity = 25;
    // Tracking and coasting are intentionally separate: a held word must stay
    // underneath the finger, irrespective of the release velocity.
    public static double ScaleDragDelta(double delta) => double.IsFinite(delta) ? delta : 0;
    private const double DecelerationRate = 2.8;
    private const double MangaDecelerationRate = 4.3;
    private const double ReleaseMultiplier = 1.6;

    public static double DragDistance(double start, double previous, double current, bool alreadyDragging) =>
        ScaleDragDelta((alreadyDragging ? previous : start) - current);

    public static double ReleaseVelocity(double fingerVelocity, double secondsSinceLastMovement, bool amplifyDrag = true)
    {
        if (!double.IsFinite(fingerVelocity) || !double.IsFinite(secondsSinceLastMovement)
            || secondsSinceLastMovement < 0 || secondsSinceLastMovement >= 0.12) return 0;
        var limit = amplifyDrag ? 8000 : 6000;
        var velocity = Math.Clamp(-fingerVelocity * (amplifyDrag ? ReleaseMultiplier : 1), -limit, limit);
        // A held finger must not retain the velocity of an earlier flick.
        if (secondsSinceLastMovement > 0.035)
            velocity *= Math.Exp(-(secondsSinceLastMovement - 0.035) / 0.025);
        return Math.Abs(velocity) >= 100 ? velocity : 0;
    }

    public static (double Distance, double Velocity) Advance(double velocity, double elapsedSeconds, bool prose = true)
    {
        if (!double.IsFinite(velocity) || !double.IsFinite(elapsedSeconds) || elapsedSeconds <= 0)
            return (0, double.IsFinite(velocity) ? velocity : 0);
        var rate = prose ? DecelerationRate : MangaDecelerationRate;
        var decay = Math.Exp(-rate * elapsedSeconds);
        return (velocity * (1 - decay) / rate, velocity * decay);
    }
}
