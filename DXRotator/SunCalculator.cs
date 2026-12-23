// =====================================================================================
//  DXRotator
//  Copyright (c) 2026 Jürgen Häfele (DL4SDW)
//
//  This program is free software: you can redistribute it and/or modify it under the
//  terms of the GNU General Public License as published by the Free Software Foundation,
//  either version 3 of the License, or (at your option) any later version.
//
//  This program is distributed in the hope that it will be useful, but WITHOUT ANY
//  WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A
//  PARTICULAR PURPOSE. See the GNU General Public License for more details.
//
//  You should have received a copy of the GNU General Public License along with this
//  program. If not, see <https://www.gnu.org/licenses/>.
// =====================================================================================

using System;

namespace DXRotator
{
    /// <summary>
    /// Time basis and solar position for the day/night map.
    ///
    /// The day/night terminator depends only on the true UTC time and on the geographic
    /// coordinates. It never depends on the local time of the PC or of the entered
    /// locator. The locator only determines where the station is placed and how the
    /// map is centred.
    /// </summary>
    internal static class SunCalculator
    {
        // Values of the INI key "PcClockMode" ([General] section).
        /// <summary>Normal Windows setup: clock and Windows time zone match (local time,
        /// or UTC with the Windows time zone set to UTC).</summary>
        public const string ClockAuto = "auto";
        /// <summary>The PC clock was set to UTC manually while the Windows time zone still
        /// holds the local zone. The displayed clock value is then taken as UTC.</summary>
        public const string ClockUtc = "utc";

        /// <summary>
        /// Normalises the clock mode value read from config.ini.
        /// Unknown values fall back to <see cref="ClockAuto"/>.
        /// </summary>
        public static string NormalizeClockMode(string value)
        {
            return string.Equals(value, ClockUtc, StringComparison.OrdinalIgnoreCase)
                ? ClockUtc
                : ClockAuto;
        }

        /// <summary>
        /// Returns the current true UTC time regardless of how the PC clock is configured.
        /// </summary>
        /// <param name="clockMode">See <see cref="ClockAuto"/> / <see cref="ClockUtc"/>.</param>
        /// <param name="windowsUtcNow"><c>DateTime.UtcNow</c>: clock combined with the Windows time zone.</param>
        /// <param name="wallClockNow"><c>DateTime.Now</c>: the value shown by the Windows clock.</param>
        public static DateTime ResolveUtcNow(string clockMode, DateTime windowsUtcNow, DateTime wallClockNow)
        {
            if (string.Equals(clockMode, ClockUtc, StringComparison.OrdinalIgnoreCase))
            {
                // The displayed clock value is UTC already; keep the digits, mark them as UTC.
                return DateTime.SpecifyKind(wallClockNow, DateTimeKind.Utc);
            }

            return windowsUtcNow;
        }

        /// <summary>
        /// Position of the sun for the given UTC time, after Meeus, "Astronomical Algorithms"
        /// (low-accuracy solar coordinates, ch. 25, and equation of time, ch. 28).
        /// Accuracy is about 0.01 degrees, i.e. well below one minute of time.
        /// </summary>
        /// <param name="utc">True UTC time.</param>
        /// <param name="declRad">Solar declination in radians (negative = southern hemisphere).</param>
        /// <param name="subsolarLonRad">Geographic longitude of the subsolar point in radians
        /// (-180..+180 degrees; the sun is directly overhead there).</param>
        public static void GetSunPosition(DateTime utc, out double declRad, out double subsolarLonRad)
        {
            const double Deg = Math.PI / 180.0;

            // Julian Date and Julian centuries since J2000.0 (UTC; the difference to TT is negligible here)
            double jd = utc.ToOADate() + 2415018.5;
            double T = (jd - 2451545.0) / 36525.0;

            // Geometric mean longitude and mean anomaly of the sun, eccentricity of the orbit
            double L0 = Norm360(280.46646 + 36000.76983 * T + 0.0003032 * T * T);
            double M = 357.52911 + 35999.05029 * T - 0.0001537 * T * T;
            double e = 0.016708634 - 0.000042037 * T - 0.0000001267 * T * T;

            // Equation of the centre -> true longitude, then apparent longitude (nutation + aberration)
            double Mr = M * Deg;
            double C = (1.914602 - 0.004817 * T - 0.000014 * T * T) * Math.Sin(Mr)
                     + (0.019993 - 0.000101 * T) * Math.Sin(2.0 * Mr)
                     + 0.000289 * Math.Sin(3.0 * Mr);
            double omega = (125.04 - 1934.136 * T) * Deg;       // ascending node of the moon's orbit
            double lambda = (L0 + C - 0.00569 - 0.00478 * Math.Sin(omega)) * Deg;

            // Obliquity of the ecliptic (mean value plus nutation term)
            double eps0 = 23.0 + (26.0 + (21.448 - 46.8150 * T - 0.00059 * T * T + 0.001813 * T * T * T) / 60.0) / 60.0;
            double eps = (eps0 + 0.00256 * Math.Cos(omega)) * Deg;

            // Declination of the sun
            declRad = Math.Asin(Math.Sin(eps) * Math.Sin(lambda));

            // Equation of time: apparent solar time minus mean solar time (radians -> minutes of time)
            double y = Math.Tan(eps / 2.0);
            y *= y;
            double L0r = L0 * Deg;
            double E = y * Math.Sin(2.0 * L0r)
                     - 2.0 * e * Math.Sin(Mr)
                     + 4.0 * e * y * Math.Sin(Mr) * Math.Cos(2.0 * L0r)
                     - 0.5 * y * y * Math.Sin(4.0 * L0r)
                     - 1.25 * e * e * Math.Sin(2.0 * Mr);
            double eotMinutes = 4.0 * E / Deg;                  // 1 degree of longitude = 4 minutes

            // Subsolar longitude: without the equation of time the sun would be over Greenwich
            // at 12:00 UTC. Every hour moves the subsolar point 15 degrees to the west.
            double utcHours = utc.Hour + utc.Minute / 60.0 + utc.Second / 3600.0 + utc.Millisecond / 3600000.0;
            double subsolarLon = -15.0 * (utcHours + eotMinutes / 60.0 - 12.0);

            subsolarLonRad = Norm180(subsolarLon) * Deg;
        }

        private static double Norm360(double deg)
        {
            deg %= 360.0;
            return deg < 0.0 ? deg + 360.0 : deg;
        }

        private static double Norm180(double deg)
        {
            deg = Norm360(deg);
            return deg > 180.0 ? deg - 360.0 : deg;
        }
    }
}
