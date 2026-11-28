using VistaDock.Core.Configuration;

namespace VistaDock.Core.Dock;

public readonly record struct IntRect(int Left, int Top, int Width, int Height)
{
    public int Right => Left + Width;
    public int Bottom => Top + Height;
    public bool Contains(int x, int y) => x >= Left && x < Right && y >= Top && y < Bottom;
}

public sealed record MonitorGeometry(
    string DeviceName,
    IntRect Bounds,
    IntRect WorkingArea,
    bool IsPrimary,
    double ScaleFactor);

public sealed record DockPlacementRequest(
    string Position,
    string Alignment,
    int Offset,
    int EdgeSpacing,
    int TaskbarClearance,
    int ContentLengthLogical,
    int ShelfThicknessLogical,
    int ExpansionAllowanceLogical,
    int WindowSlackLogical,
    bool IsHidden,
    int AutoHidePeekPx = 4);

public sealed record DockWindowPlacement(
    IntRect WindowBounds,
    IntRect ShelfBoundsInWindow,
    IntRect ShelfBoundsScreen,
    IntRect EdgeTriggerBoundsScreen,
    bool IsHorizontal,
    double ScaleFactor);

/// <summary>
/// Computes orientation-aware physical-pixel dock window bounds, shelf bounds,
/// alignment, taskbar clearance, and edge-hover triggers across all 4 screen edges.
/// </summary>
public static class DockLayoutCalculator
{
    public static DockWindowPlacement Calculate(MonitorGeometry monitor, DockPlacementRequest request)
    {
        var edge = DockEdges.Normalize(request.Position);
        var align = DockAlignments.Normalize(request.Alignment);
        double scale = Math.Clamp(monitor.ScaleFactor, 1.0, 4.0);
        bool horizontal = DockEdges.IsHorizontal(edge);

        int ScalePx(int logical) => (int)Math.Round(logical * scale);

        int shelfLen = Math.Max(ScalePx(120), ScalePx(request.ContentLengthLogical));
        int shelfThick = Math.Max(ScalePx(40), ScalePx(request.ShelfThicknessLogical));
        int expandPx = Math.Max(0, ScalePx(request.ExpansionAllowanceLogical));
        int slackPx = Math.Max(0, ScalePx(request.WindowSlackLogical));
        int edgeGap = Math.Max(0, ScalePx(request.EdgeSpacing));
        int offsetPx = ScalePx(request.Offset);

        // WorkingArea already excludes the Windows taskbar on all edges.
        // Add explicit extra TaskbarClearance if the taskbar sits on this dock's edge.
        var work = monitor.WorkingArea;
        var full = monitor.Bounds;
        int extraClearance = 0;
        if (edge == DockEdges.Top && work.Top > full.Top)
            extraClearance = ScalePx(request.TaskbarClearance);
        else if (edge == DockEdges.Bottom && work.Bottom < full.Bottom)
            extraClearance = ScalePx(request.TaskbarClearance);
        else if (edge == DockEdges.Left && work.Left > full.Left)
            extraClearance = ScalePx(request.TaskbarClearance);
        else if (edge == DockEdges.Right && work.Right < full.Right)
            extraClearance = ScalePx(request.TaskbarClearance);

        int effectiveEdgeGap = edgeGap + extraClearance;

        if (horizontal)
        {
            int maxWinW = Math.Max(200, work.Width);
            int winW = Math.Min(maxWinW, shelfLen + slackPx * 2);
            int clampedShelfW = Math.Min(shelfLen, Math.Max(120, work.Width - ScalePx(16)));
            int winH = Math.Min(work.Height, shelfThick + expandPx + ScalePx(52));

            int alignedShelfX = align switch
            {
                DockAlignments.Start => work.Left + ScalePx(12) + offsetPx,
                DockAlignments.End => work.Right - clampedShelfW - ScalePx(12) + offsetPx,
                DockAlignments.Custom => work.Left + Math.Max(0, (work.Width - clampedShelfW) / 2) + offsetPx,
                _ => work.Left + (work.Width - clampedShelfW) / 2 + offsetPx
            };

            alignedShelfX = Math.Clamp(alignedShelfX, work.Left + ScalePx(4), Math.Max(work.Left + ScalePx(4), work.Right - clampedShelfW - ScalePx(4)));

            int winX = Math.Clamp(
                alignedShelfX - Math.Max(0, (winW - clampedShelfW) / 2),
                work.Left,
                Math.Max(work.Left, work.Right - winW));

            int shelfXInWin = Math.Clamp(alignedShelfX - winX, 0, Math.Max(0, winW - clampedShelfW));

            int winY;
            int shelfYInWin;
            int triggerY;
            int peek = Math.Clamp(request.AutoHidePeekPx, 2, 12);

            if (edge == DockEdges.Top)
            {
                shelfYInWin = ScalePx(4);
                winY = request.IsHidden
                    ? work.Top - (shelfYInWin + shelfThick) + peek
                    : work.Top + effectiveEdgeGap;
                triggerY = work.Top;
            }
            else
            {
                shelfYInWin = Math.Max(0, winH - shelfThick - ScalePx(4));
                winY = request.IsHidden
                    ? work.Bottom - shelfYInWin - peek
                    : work.Bottom - effectiveEdgeGap - winH;
                triggerY = work.Bottom - peek;
            }

            var winRect = new IntRect(winX, winY, winW, winH);
            var shelfInWin = new IntRect(shelfXInWin, shelfYInWin, clampedShelfW, shelfThick);
            var shelfScreen = new IntRect(winX + shelfXInWin, winY + shelfYInWin, clampedShelfW, shelfThick);
            var triggerScreen = new IntRect(alignedShelfX, triggerY, clampedShelfW, peek);

            return new DockWindowPlacement(winRect, shelfInWin, shelfScreen, triggerScreen, true, scale);
        }
        else
        {
            int maxWinH = Math.Max(200, work.Height);
            int winH = Math.Min(maxWinH, shelfLen + slackPx * 2);
            int clampedShelfH = Math.Min(shelfLen, Math.Max(120, work.Height - ScalePx(16)));
            int winW = Math.Min(work.Width, shelfThick + expandPx + ScalePx(52));

            int alignedShelfY = align switch
            {
                DockAlignments.Start => work.Top + ScalePx(12) + offsetPx,
                DockAlignments.End => work.Bottom - clampedShelfH - ScalePx(12) + offsetPx,
                DockAlignments.Custom => work.Top + Math.Max(0, (work.Height - clampedShelfH) / 2) + offsetPx,
                _ => work.Top + (work.Height - clampedShelfH) / 2 + offsetPx
            };

            alignedShelfY = Math.Clamp(alignedShelfY, work.Top + ScalePx(4), Math.Max(work.Top + ScalePx(4), work.Bottom - clampedShelfH - ScalePx(4)));

            int winY = Math.Clamp(
                alignedShelfY - Math.Max(0, (winH - clampedShelfH) / 2),
                work.Top,
                Math.Max(work.Top, work.Bottom - winH));

            int shelfYInWin = Math.Clamp(alignedShelfY - winY, 0, Math.Max(0, winH - clampedShelfH));

            int winX;
            int shelfXInWin;
            int triggerX;
            int peek = Math.Clamp(request.AutoHidePeekPx, 2, 12);

            if (edge == DockEdges.Left)
            {
                shelfXInWin = ScalePx(4);
                winX = request.IsHidden
                    ? work.Left - (shelfXInWin + shelfThick) + peek
                    : work.Left + effectiveEdgeGap;
                triggerX = work.Left;
            }
            else
            {
                shelfXInWin = Math.Max(0, winW - shelfThick - ScalePx(4));
                winX = request.IsHidden
                    ? work.Right - shelfXInWin - peek
                    : work.Right - effectiveEdgeGap - winW;
                triggerX = work.Right - peek;
            }

            var winRect = new IntRect(winX, winY, winW, winH);
            var shelfInWin = new IntRect(shelfXInWin, shelfYInWin, shelfThick, clampedShelfH);
            var shelfScreen = new IntRect(winX + shelfXInWin, winY + shelfYInWin, shelfThick, clampedShelfH);
            var triggerScreen = new IntRect(triggerX, alignedShelfY, peek, clampedShelfH);

            return new DockWindowPlacement(winRect, shelfInWin, shelfScreen, triggerScreen, false, scale);
        }
    }
}
