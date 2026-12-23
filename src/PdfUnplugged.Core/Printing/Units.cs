// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using System.Drawing;

namespace PdfUnplugged.Core.Printing;

/// <summary>Lengths as the user's country writes them: millimetres or inches.</summary>
public static class Units
{
    public static bool Metric => System.Globalization.RegionInfo.CurrentRegion.IsMetric;
    public static string Name => Metric ? "mm" : "in";
    public static float ToUser(float points) => Metric ? points / 72f * 25.4f : points / 72f;
    public static float FromUser(float v) => Metric ? v / 25.4f * 72f : v * 72f;
    public static string Size(SizeF pts) => Metric
        ? $"{pts.Width / 72f * 25.4f:0} x {pts.Height / 72f * 25.4f:0} mm"
        : $"{pts.Width / 72f:0.##} x {pts.Height / 72f:0.##} in";
}
