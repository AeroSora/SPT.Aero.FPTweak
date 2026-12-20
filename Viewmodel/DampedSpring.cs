using System;

namespace ViewmodelMod
{
    // The exact step of a damped spring over a time dt, so the motion takes the same real time at any frame time. The
    // state is the displacement x from the target and the velocity v of x'' = -stiffness x - dampCoeff v; the new
    // state is a linear function of the old one, given by the four factors below. It does not use Unity, so it is
    // tested on its own (Tests/DampedSpring.Tests).
    internal readonly struct DampedSpring
    {
        public readonly float PositionFromPosition;
        public readonly float PositionFromVelocity;
        public readonly float VelocityFromPosition;
        public readonly float VelocityFromVelocity;

        DampedSpring(double pp, double pv, double vp, double vv)
        {
            PositionFromPosition = (float)pp;
            PositionFromVelocity = (float)pv;
            VelocityFromPosition = (float)vp;
            VelocityFromVelocity = (float)vv;
        }

        // The identity: no time has passed.
        public static DampedSpring None => new DampedSpring(1.0, 0.0, 0.0, 1.0);

        // The factors for a step of dt seconds; the identity when dt is 0 or less. With a = dampCoeff / 2 and q =
        // stiffness - a^2 the solution is e^(-a t) (C x0 + S (v0 + a x0)), where C is cos(w t) and S is sin(w t) / w
        // for q = w^2 (cosh and sinh for q below 0). Near q = 0 both come from their power series, which stays
        // accurate where the closed forms lose all digits.
        public static DampedSpring For(float stiffness, float dampCoeff, float dt)
        {
            if (!(dt > 0f)) return None;
            double k = stiffness, t = dt;
            double a = 0.5 * dampCoeff;
            double q = k - a * a;
            double z = q * t * t;
            double ec, es; // e^(-a t) C and e^(-a t) S

            if (Math.Abs(z) < 1.0)
            {
                // C = sum (-q t^2)^n / (2n)!, S = t sum (-q t^2)^n / (2n+1)!
                double c = 1.0, s = 1.0, term = 1.0;
                for (int n = 1; n <= 14; n++)
                {
                    term *= -z / ((2 * n - 1) * (double)(2 * n));
                    c += term;
                    s += term / (2 * n + 1);
                }
                double e = Math.Exp(-a * t);
                ec = e * c;
                es = e * s * t;
            }
            else if (q > 0.0)
            {
                double w = Math.Sqrt(q);
                double e = Math.Exp(-a * t);
                ec = e * Math.Cos(w * t);
                es = e * Math.Sin(w * t) / w;
            }
            else
            {
                // Overdamped: e^(-a t) cosh(m t) and e^(-a t) sinh(m t) / m from the two decay rates, which
                // never overflow. The slow rate a - m is k / (a + m), exact where a - m would cancel.
                double m = Math.Sqrt(-q);
                double slow = k / (a + m);
                double e1 = Math.Exp(-slow * t);
                double e2 = Math.Exp(-(a + m) * t);
                ec = 0.5 * (e1 + e2);
                es = 0.5 * (e1 - e2) / m;
            }

            return new DampedSpring(ec + a * es, es, -k * es, ec - a * es);
        }
    }
}
