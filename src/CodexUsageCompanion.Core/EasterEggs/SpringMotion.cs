using System.Numerics;

namespace CodexUsageCompanion.EasterEggs;

/// <summary>Coordinates are source-monitor DIPs; fixed substeps decouple rendering.</summary>
public sealed class SpringMotion
{
    private const double StepSeconds = 1d / 240;
    private const float Omega = 14;
    private const float DampingRatio = .65f;
    private double _remainder;

    public SpringMotion(Vector2 position, Vector2 velocity)
    {
        Position = position;
        Velocity = LimitVelocity(velocity);
    }

    public Vector2 Position { get; private set; }
    public Vector2 Velocity { get; private set; }
    public static Vector2 LimitVelocity(Vector2 velocity) => velocity.LengthSquared() > 2500 * 2500
        ? Vector2.Normalize(velocity) * 2500 : velocity;

    public void Step(double seconds, Vector2 anchor)
    {
        // Do not replay seconds of stale frames after suspend or a blocked dispatcher.
        _remainder += Math.Clamp(seconds, 0, .25);
        while (_remainder + 1e-10 >= StepSeconds)
        {
            Vector2 acceleration = -Omega * Omega * (Position - anchor)
                - 2 * DampingRatio * Omega * Velocity;
            Velocity += acceleration * (float)StepSeconds;
            Position += Velocity * (float)StepSeconds;
            _remainder -= StepSeconds;
        }
    }

    public bool IsSettled(Vector2 anchor) =>
        Vector2.DistanceSquared(Position, anchor) < .25 && Velocity.LengthSquared() < 25;
}
