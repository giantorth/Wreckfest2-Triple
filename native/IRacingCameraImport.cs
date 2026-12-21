using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

sealed class IRacingCameraImport {
    public decimal? HeightCentimetres { get; private set; }
    public decimal? PitchDegrees { get; private set; }
    public decimal? VerticalFov { get; private set; }
    public bool FovOutsideRange { get; private set; }

    public static IRacingCameraImport Read(string path, decimal minFov, decimal maxFov) {
        var view = ReadViewSection(path);
        decimal? height = ReadNumber(view, "driverHeightAdj", -.5m, .5m);
        decimal? horizontal = ReadNumber(view, "drivingCamFOV", 1, 270);
        decimal? horizon = ReadNumber(view, "DrivingVanishY", -1, 1);
        var result = new IRacingCameraImport {
            HeightCentimetres = height.HasValue ? (decimal?)Round((double)height.Value * 100) : null
        };

        if (horizontal.HasValue) {
            // The mod uses three equal horizontal spans with matching edge rays.
            const double radians = Math.PI / 180;
            const double eyeAspect = 16.0 / 9; // Same lens at 1920x1080, 2560x1440 and 3840x2160.
            double halfVerticalTangent = Math.Tan((double)horizontal.Value * radians / 6) / eyeAspect;
            decimal vertical = Round(2 * Math.Atan(halfVerticalTangent) / radians);
            result.FovOutsideRange = vertical < minFov || vertical > maxFov;
            if (!result.FovOutsideRange) {
                result.VerticalFov = vertical;
                if (horizon.HasValue) {
                    // Match the shifted centre horizon with a camera rotation.
                    result.PitchDegrees = Round(-Math.Atan((double)horizon.Value * halfVerticalTangent) / radians);
                }
            }
        }
        if (horizon == 0) result.PitchDegrees = 0;
        return result;
    }

    static Dictionary<string, string> ReadViewSection(string path) {
        var view = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        bool inView = false;
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var reader = new StreamReader(stream)) {
            if (stream.Length > 1024 * 1024) throw new FormatException("The file is too large to be app.ini.");
            string line;
            while ((line = reader.ReadLine()) != null) {
                int comment = line.IndexOfAny(new[] { ';', '#' });
                if (comment >= 0) line = line.Substring(0, comment);
                line = line.Trim();
                if (line.StartsWith("[", StringComparison.Ordinal)) {
                    inView = line.Equals("[View]", StringComparison.OrdinalIgnoreCase);
                    continue;
                }
                if (!inView) continue;
                int separator = line.IndexOf('=');
                if (separator <= 0) continue;
                view[line.Substring(0, separator).Trim()] = line.Substring(separator + 1).Trim();
            }
        }
        return view;
    }

    static decimal? ReadNumber(Dictionary<string, string> view, string key, decimal min, decimal max) {
        string raw;
        if (!view.TryGetValue(key, out raw)) return null;
        decimal value;
        if (!Decimal.TryParse(raw.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) ||
            value < min || value > max) {
            throw new FormatException("Check the value of " + key + " in the [View] section.");
        }
        return value;
    }

    static decimal Round(double degrees) {
        return Math.Round((decimal)degrees, 1, MidpointRounding.AwayFromZero);
    }
}
