using System.Text.Json.Nodes;
using StreamerMode.Core.Detection;

namespace StreamerMode.Core.Obs;

/// <summary>
/// Rechnet Bildschirm-Pixel in OBS-Leinwand-Koordinaten um, anhand der Position, Größe und
/// des Zuschnitts der „Bildschirmaufnahme“-Quelle in der Szene.
/// </summary>
public sealed class ObsMaskLayout
{
    private readonly double _contentX, _contentY, _sx, _sy;
    private readonly double _cropL, _cropT, _cw, _ch;

    public ObsMaskLayout(double contentX, double contentY, double scaleX, double scaleY,
        double cropLeft, double cropTop, double croppedWidth, double croppedHeight)
    {
        _contentX = contentX; _contentY = contentY; _sx = scaleX; _sy = scaleY;
        _cropL = cropLeft; _cropT = cropTop; _cw = croppedWidth; _ch = croppedHeight;
    }

    /// <summary>Liest das sceneItemTransform aus obs-websocket.</summary>
    public static ObsMaskLayout FromTransform(JsonNode t)
    {
        double D(string k) => t[k]?.GetValue<double>() ?? 0;
        int I(string k) => (int)(t[k]?.GetValue<double>() ?? 0);

        double srcW = D("sourceWidth"), srcH = D("sourceHeight");
        double cropL = D("cropLeft"), cropR = D("cropRight"), cropT = D("cropTop"), cropB = D("cropBottom");
        double cw = Math.Max(1, srcW - cropL - cropR), ch = Math.Max(1, srcH - cropT - cropB);
        double posX = D("positionX"), posY = D("positionY");
        int align = I("alignment");
        string bounds = t["boundsType"]?.GetValue<string>() ?? "OBS_BOUNDS_NONE";

        double sx, sy, boxW, boxH;
        if (bounds == "OBS_BOUNDS_NONE")
        {
            sx = D("scaleX"); sy = D("scaleY");
            boxW = cw * sx; boxH = ch * sy;
        }
        else
        {
            boxW = D("boundsWidth"); boxH = D("boundsHeight");
            double fx = boxW / cw, fy = boxH / ch;
            (sx, sy) = bounds switch
            {
                "OBS_BOUNDS_STRETCH" => (fx, fy),
                "OBS_BOUNDS_SCALE_OUTER" => (Math.Max(fx, fy), Math.Max(fx, fy)),
                "OBS_BOUNDS_SCALE_TO_WIDTH" => (fx, fx),
                "OBS_BOUNDS_SCALE_TO_HEIGHT" => (fy, fy),
                "OBS_BOUNDS_MAX_ONLY" => (Math.Min(1, Math.Min(fx, fy)), Math.Min(1, Math.Min(fx, fy))),
                _ => (Math.Min(fx, fy), Math.Min(fx, fy)), // SCALE_INNER
            };
        }

        var (ax, ay) = AlignOffset(align, boxW, boxH);
        double boxX = posX + ax, boxY = posY + ay;
        double contentX = boxX, contentY = boxY;
        if (bounds != "OBS_BOUNDS_NONE")
        {
            // Inhalt innerhalb des Rahmens ausrichten
            int ba = I("boundsAlignment");
            double w = cw * sx, h = ch * sy;
            contentX += (ba & 1) != 0 ? 0 : (ba & 2) != 0 ? boxW - w : (boxW - w) / 2;
            contentY += (ba & 4) != 0 ? 0 : (ba & 8) != 0 ? boxH - h : (boxH - h) / 2;
        }
        return new ObsMaskLayout(contentX, contentY, sx, sy, cropL, cropT, cw, ch);
    }

    private static (double, double) AlignOffset(int align, double w, double h) =>
        ((align & 1) != 0 ? 0 : (align & 2) != 0 ? -w : -w / 2,
         (align & 4) != 0 ? 0 : (align & 8) != 0 ? -h : -h / 2);

    /// <summary>Bildschirm-Rechteck (Pixel relativ zum Monitor) → Leinwand-Rechteck. Null, wenn weggeschnitten.</summary>
    public PixelRect? Map(PixelRect r)
    {
        double x1 = Math.Clamp(r.X - _cropL, 0, _cw), x2 = Math.Clamp(r.Right - _cropL, 0, _cw);
        double y1 = Math.Clamp(r.Y - _cropT, 0, _ch), y2 = Math.Clamp(r.Bottom - _cropT, 0, _ch);
        if (x2 - x1 < 0.5 || y2 - y1 < 0.5) return null;
        return new PixelRect(_contentX + x1 * _sx, _contentY + y1 * _sy, (x2 - x1) * _sx, (y2 - y1) * _sy);
    }
}
