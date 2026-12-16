using System;

namespace KingdomEnhancedMod
{
    /// <summary>
    /// Overview-only geometry for the native graphic union and the extension shores.
    /// State graphics retain their measured size and root-relative offset.
    /// No Unity, hooks, allocations, native state changes, or periodic corrections.
    /// </summary>
    internal static class MountIslandCompactLayout
    {
        internal const float SafeMargin = 2f;
        internal const float RowMargin = 1.5f;
        internal const float NativeGap = 2f;
        internal const float PairGap = 4f;
        private const int SearchSteps = 24;
        // Only comparison tolerance for float output rounding; never enlarges the usable paper.
        private const double GapTolerance = 0.0001;

        private readonly struct Bounds
        {
            internal readonly double X0, Y0, X1, Y1;
            internal Bounds(double x0, double y0, double x1, double y1)
            { X0 = x0; Y0 = y0; X1 = x1; Y1 = y1; }
            internal double Width => X1 - X0;
            internal double Height => Y1 - Y0;
            internal double Cx => X0 + Width * 0.5;
            internal double Cy => Y0 + Height * 0.5;
        }

        internal static bool TryPlan(in MountIslandFrame visible, float buttonBand,
            in MountIslandFrame nativeUnion, float baseWidth, float baseHeight,
            bool hasFixedState, in MountIslandFrame fixedStateUnion,
            out MountIslandFrame upper, out MountIslandFrame band,
            out MountIslandFrame primary, out MountIslandFrame secondary, out float scale)
        {
            primary = secondary = default;
            Span<MountIslandFrame> slots = stackalloc MountIslandFrame[2];
            if (!TryPlanRow(visible, buttonBand, nativeUnion, baseWidth, baseHeight, hasFixedState,
                fixedStateUnion, out upper, out band, slots, out scale)) return false;
            primary = slots[0];
            secondary = slots[1];
            return true;
        }

        internal static bool TryPlanRow(in MountIslandFrame visible, float buttonBand,
            in MountIslandFrame nativeUnion, float baseWidth, float baseHeight,
            bool hasFixedState, in MountIslandFrame fixedStateUnion, int count,
            out MountIslandFrame upper, out MountIslandFrame band, MountIslandFrame[] slots, out float scale)
        {
            upper = band = default;
            scale = 0f;
            return count >= 1 && slots != null && slots.Length >= count
                && TryPlanRow(visible, buttonBand, nativeUnion, baseWidth, baseHeight, hasFixedState,
                    fixedStateUnion, out upper, out band, slots.AsSpan(0, count), out scale);
        }

        private static bool TryPlanRow(in MountIslandFrame visible, float buttonBand,
            in MountIslandFrame nativeUnion, float baseWidth, float baseHeight,
            bool hasFixedState, in MountIslandFrame fixedStateUnion,
            out MountIslandFrame upper, out MountIslandFrame band, Span<MountIslandFrame> slots, out float scale)
        {
            upper = band = default;
            scale = 0f;
            if (!TryBounds(visible, out Bounds v) || !TryBounds(nativeUnion, out Bounds n)
                || !Finite(buttonBand) || buttonBand < 0f
                || !Finite(baseWidth) || !Finite(baseHeight) || baseWidth <= 0f || baseHeight <= 0f)
                return false;

            Bounds state = default;
            if (hasFixedState)
            {
                if (!TryBounds(fixedStateUnion, out state)) return false;
            }
            else if (fixedStateUnion.X0 != 0f || fixedStateUnion.Y0 != 0f
                || fixedStateUnion.X1 != 0f || fixedStateUnion.Y1 != 0f)
                return false;

            // The native map's button band is at the top (positive paper y).
            var usable = new Bounds(v.X0 + SafeMargin, v.Y0 + SafeMargin,
                v.X1 - SafeMargin, v.Y1 - buttonBand - SafeMargin);
            if (!(usable.Width > 0.0) || !(usable.Height > 0.0)) return false;

            // Each constraint grows monotonically with scale, including the union with fixed state.
            if (!Fits(0.0, usable, n, baseWidth, baseHeight, hasFixedState, state, slots.Length)) return false;
            double low = 0.0;
            if (Fits(1.0, usable, n, baseWidth, baseHeight, hasFixedState, state, slots.Length)) low = 1.0;
            else
            {
                double high = 1.0;
                for (int i = 0; i < SearchSteps; i++)
                {
                    double mid = (low + high) * 0.5;
                    if (Fits(mid, usable, n, baseWidth, baseHeight, hasFixedState, state, slots.Length)) low = mid;
                    else high = mid;
                }
            }

            // Converting the last feasible double must not round up to an unverified scale.
            float candidateScale = (float)low;
#if NETSTANDARD2_1
            if (candidateScale > low) candidateScale = MonoBclCompat.BitDecrement(candidateScale);
#else
            if (candidateScale > low) candidateScale = MathF.BitDecrement(candidateScale);
#endif
            if (!(candidateScale > 0f) || !Fits(candidateScale, usable, n, baseWidth,
                baseHeight, hasFixedState, state, slots.Length)) return false;

            Bounds envelope = RowEnvelope(candidateScale, baseWidth, baseHeight, hasFixedState, state);
            double nativeHeight = n.Height * candidateScale;
            double reserve = envelope.Height + 2.0 * RowMargin;
            double totalHeight = nativeHeight + NativeGap + reserve;
            double slack = Math.Max(0.0, usable.Height - totalHeight);
            // Reserve a little room for the Unity world-corner readback.
            double upperSlack = Math.Min(0.1, slack);
            double rowY0 = usable.Y0 + (slack - upperSlack) * 0.5;
            double rowY1 = rowY0 + reserve;
            double upperY0 = rowY1 + NativeGap;
            double upperY1 = slack == 0.0 ? usable.Y1 : Math.Min(usable.Y1, upperY0 + nativeHeight + upperSlack);
            double groupWidth = slots.Length * envelope.Width + (slots.Length - 1) * PairGap;
            double firstCx = (usable.Cx - groupWidth * 0.5) - envelope.X0;
            double rootCy = rowY0 + RowMargin - envelope.Y0;
            double halfWidth = baseWidth * (double)candidateScale * 0.5;
            double halfHeight = baseHeight * (double)candidateScale * 0.5;

            // Keep the float edges on the paper and preserve the full native height even at the top limit.
            float x0 = FloatAtLeast(usable.X0), x1 = FloatAtMost(usable.X1);
            float topY1 = Math.Min(FloatAtMost(usable.Y1), FloatAtLeast(upperY1));
            float topY0 = FloatAtMost(Math.Min(upperY0, topY1 - nativeHeight));
            float bandY0 = Math.Max(FloatAtLeast(usable.Y0), FloatAtMost(rowY0));
            float bandY1 = FloatAtMost((double)topY0 - NativeGap);
            if (!TryFrame(x0, bandY0, x1, bandY1, out var row)
                || !TryFrame(x0, topY0, x1, topY1, out var top)) return false;

            for (int i = 0; i < slots.Length; i++)
            {
                // Preserve the original operation order for the legacy right-hand frame.
                double cx = slots.Length == 2 && i == 1
                    ? firstCx + envelope.Width + PairGap
                    : firstCx + i * (envelope.Width + PairGap);
                if (!TryFrame(cx - halfWidth, rootCy - halfHeight,
                    cx + halfWidth, rootCy + halfHeight, out slots[i])) return false;
            }
            if (!Verify(usable, nativeUnion, top, row, slots, candidateScale,
                hasFixedState, fixedStateUnion)) return false;

            upper = top;
            band = row;
            scale = candidateScale;
            return true;
        }

        internal static bool TryPlanEgyptArc(in MountIslandFrame visible, float buttonBand,
            ReadOnlySpan<MountIslandFrame> nativeBoxes, in MountIslandFrame nativeUnion,
            float maxNativeWidth, float aspect, bool hasFixedState, in MountIslandFrame fixedStateUnion,
            out MountIslandFrame upper, out MountIslandFrame band, MountIslandFrame[] slots, out float scale)
        {
            upper = band = default;
            scale = 0f;
            if (nativeBoxes.IsEmpty || slots == null || slots.Length < 3
                || !TryBounds(visible, out Bounds v) || !TryBounds(nativeUnion, out Bounds native)
                || !Finite(buttonBand) || buttonBand < 0f || !Finite(maxNativeWidth) || maxNativeWidth <= 0f
                || !Finite(aspect) || aspect <= 0f) return false;
            foreach (var box in nativeBoxes)
                if (!TryBounds(box, out Bounds bounds) || !Inside(bounds, native)) return false;

            Bounds state = default;
            if (hasFixedState)
            {
                if (!TryBounds(fixedStateUnion, out state)) return false;
            }
            else if (fixedStateUnion.X0 != 0f || fixedStateUnion.Y0 != 0f
                || fixedStateUnion.X1 != 0f || fixedStateUnion.Y1 != 0f) return false;

            var usable = new Bounds(v.X0 + SafeMargin, v.Y0 + SafeMargin,
                v.X1 - SafeMargin, v.Y1 - buttonBand - SafeMargin);
            if (usable.Width <= 2.0 * PairGap || usable.Height <= 0.0) return false;

            double width = 0.84 * maxNativeWidth, height = width / aspect;
            Span<double> nominalCenters = stackalloc double[] { 0.1340 * native.Width, 0.5101 * native.Width, 0.9041 * native.Width };
            // Scale-invariant bay barrier selection: if a lower-row central island's outer edge
            // intrudes slightly into the west (#7) or east (#9) slot, nudge that slot horizontally
            // into the open bay so the full click rect and fixed state clear it without losing arc lift.
            // Wide obstructions spanning the slot center (including a flat bottom wall) fall through to vertical clamping.
            double westBarrier = double.PositiveInfinity, eastBarrier = double.NegativeInfinity;
            double lowRowLimit = 0.35 * native.Height;
            foreach (var box in nativeBoxes)
            {
                if (box.Y0 - native.Y0 >= lowRowLimit) continue;
                double leftEdge = box.X0 - native.X0, rightEdge = box.X1 - native.X0;
                if (leftEdge > nominalCenters[0] && leftEdge - nominalCenters[0] <= 0.60 * width)
                    westBarrier = Math.Min(westBarrier, leftEdge);
                if (rightEdge < nominalCenters[2] && nominalCenters[2] - rightEdge <= 0.60 * width)
                    eastBarrier = Math.Max(eastBarrier, rightEdge);
            }

            Span<Bounds> shores = stackalloc Bounds[3];
            double low = 0.0, high = 1.0, best = 0.0;
            Bounds combined = BuildEgyptArc(1.0, nativeBoxes, native, nominalCenters, westBarrier, eastBarrier,
                width, height, hasFixedState, state, shores, out bool separated);
            if (combined.Width + GapTolerance <= usable.Width && combined.Height + GapTolerance <= usable.Height)
                best = separated ? 1.0 : 0.0;
            else
            {
                for (int step = 0; step < SearchSteps; step++)
                {
                    double mid = (low + high) * 0.5;
                    combined = BuildEgyptArc(mid, nativeBoxes, native, nominalCenters, westBarrier, eastBarrier,
                        width, height, hasFixedState, state, shores, out separated);
                    if (combined.Width + GapTolerance > usable.Width || combined.Height + GapTolerance > usable.Height)
                        high = mid;
                    else
                    {
                        // With fixed state graphics, the pair gap may impose a minimum scale.
                        low = mid;
                        if (separated) best = mid;
                    }
                }
            }

            float candidate = FloatAtMost(best);
            if (candidate <= 0f) return false;
            combined = BuildEgyptArc(candidate, nativeBoxes, native, nominalCenters, westBarrier, eastBarrier,
                width, height, hasFixedState, state, shores, out separated);
            double x = usable.Cx - combined.Cx, y = usable.Cy - combined.Cy;
            if (!separated || !TryFrame(x, y, x + native.Width * candidate, y + native.Height * candidate, out var top))
                return false;
            Span<MountIslandFrame> planned = stackalloc MountIslandFrame[3];
            Bounds row = default;
            for (int i = 0; i < planned.Length; i++)
            {
                Bounds shore = shores[i];
                if (!TryFrame(x + shore.X0, y + shore.Y0, x + shore.X1, y + shore.Y1, out planned[i])
                    || !TryBounds(planned[i], out Bounds rounded)) return false;
                Bounds envelope = OutputEnvelope(rounded, hasFixedState, fixedStateUnion);
                row = i == 0 ? envelope : Union(row, envelope);
            }
            if (!TryFrame(FloatAtMost(row.X0), FloatAtMost(row.Y0),
                FloatAtLeast(row.X1), FloatAtLeast(row.Y1), out var bottom)) return false;

            if (!VerifyEgyptArc(usable, nativeBoxes, nativeUnion, top, bottom, planned,
                candidate, hasFixedState, fixedStateUnion)) return false;
            planned.CopyTo(slots);
            upper = top;
            band = bottom;
            scale = candidate;
            return true;
        }

        private static Bounds BuildEgyptArc(double scale, ReadOnlySpan<MountIslandFrame> nativeBoxes,
            in Bounds native, ReadOnlySpan<double> nominalCenters, double westBarrier, double eastBarrier,
            double baseWidth, double baseHeight, bool hasState, in Bounds state, Span<Bounds> shores,
            out bool separated)
        {
            double width = baseWidth * scale, height = baseHeight * scale;
            Span<double> cx = stackalloc double[]
            {
                nominalCenters[0] * scale,
                nominalCenters[1] * scale,
                nominalCenters[2] * scale
            };
            if (westBarrier < double.PositiveInfinity)
            {
                double rightReach = hasState ? Math.Max(width * 0.5, state.X1) : width * 0.5;
                cx[0] = Math.Min(cx[0], westBarrier * scale - rightReach - GapTolerance);
            }
            if (eastBarrier > double.NegativeInfinity)
            {
                double leftReach = hasState ? Math.Min(-width * 0.5, state.X0) : -width * 0.5;
                cx[2] = Math.Max(cx[2], eastBarrier * scale - leftReach + GapTolerance);
            }
            // First clear the center shore, landmark, and fixed state. Lowering the arc baseline
            // together preserves the approved lifts when NativeGap or fixed state binds below native islands.
            double top8 = ClampEgyptTop(1, -0.242 * height, cx[1], width, height,
                scale, native, nativeBoxes, hasState, state);
            double previousRight = 0.0, landmarkTop = 0.0;
            separated = true;
            Bounds band = default;
            for (int i = 0; i < shores.Length; i++)
            {
                double top = top8 + (i == 0 ? 0.497 : i == 2 ? 0.396 : 0.0) * height;
                if (i != 1) top = ClampEgyptTop(i, top, cx[i], width, height, scale, native, nativeBoxes, hasState, state);

                double cy = top - height * 0.5;
                shores[i] = new Bounds(cx[i] - width * 0.5, top - height, cx[i] + width * 0.5, top);
                Bounds slot = hasState ? Union(shores[i], new Bounds(cx[i] + state.X0, cy + state.Y0,
                    cx[i] + state.X1, cy + state.Y1)) : shores[i];
                if (i > 0 && slot.X0 - previousRight < PairGap) separated = false;
                previousRight = slot.X1;
                landmarkTop = Math.Max(landmarkTop, top + EgyptLandmarkOverhang(i, height));
                band = i == 0 ? slot : Union(band, slot);
            }
            return Union(band, new Bounds(0.0, 0.0, native.Width * scale, Math.Max(native.Height * scale, landmarkTop)));
        }

        private static double ClampEgyptTop(int slot, double top, double cx, double width, double height,
            double scale, in Bounds native, ReadOnlySpan<MountIslandFrame> nativeBoxes,
            bool hasState, in Bounds state)
        {
            double overhang = EgyptLandmarkOverhang(slot, height);
            double lmCx = EgyptLandmarkCenter(slot, cx, width);
            double lmHalf = (44.0 / 228.0) * width;
            double shoreLeft = cx - width * 0.5, shoreRight = cx + width * 0.5;
            foreach (var box in nativeBoxes)
            {
                double nx0 = (box.X0 - native.X0) * scale, nx1 = (box.X1 - native.X0) * scale;
                double limit = (box.Y0 - native.Y0) * scale - NativeGap - GapTolerance;
                if (EgyptSpansOverlap(lmCx - lmHalf, lmCx + lmHalf, nx0, nx1)) top = Math.Min(top, limit - overhang);
                if (EgyptSpansOverlap(shoreLeft, shoreRight, nx0, nx1)) top = Math.Min(top, limit);
                if (hasState && EgyptSpansOverlap(cx + state.X0, cx + state.X1, nx0, nx1))
                    top = Math.Min(top, limit + height * 0.5 - state.Y1);
            }
            return top;
        }

        private static bool VerifyEgyptArc(in Bounds usable, ReadOnlySpan<MountIslandFrame> nativeBoxes,
            in MountIslandFrame nativeUnion, in MountIslandFrame upper, in MountIslandFrame band,
            ReadOnlySpan<MountIslandFrame> slots, float scale, bool hasState, in MountIslandFrame state)
        {
            if (!TryBounds(upper, out Bounds u) || !TryBounds(band, out Bounds b)
                || !Inside(u, usable) || !Inside(b, usable)) return false;

            double previousRight = 0.0;
            for (int i = 0; i < slots.Length; i++)
            {
                if (!TryBounds(slots[i], out Bounds shore)) return false;
                Bounds envelope = OutputEnvelope(shore, hasState, state);
                double lmTop = shore.Y1 + EgyptLandmarkOverhang(i, shore.Height);
                double lmCx = EgyptLandmarkCenter(i, shore.Cx, shore.Width);
                double lmHalf = (44.0 / 228.0) * shore.Width;
                if (!Inside(envelope, b) || lmTop > usable.Y1
                    || (i > 0 && envelope.X0 - previousRight < PairGap - GapTolerance)) return false;
                previousRight = envelope.X1;
                foreach (var box in nativeBoxes)
                {
                    if (!TryTransformFrame(nativeUnion, upper, scale, box, out var nb) || !nb.IsInside(upper))
                        return false;
                    double limit = (double)nb.Y0 - NativeGap;
                    if ((lmTop > limit && EgyptSpansOverlap(lmCx - lmHalf, lmCx + lmHalf, nb.X0, nb.X1))
                        || (shore.Y1 > limit && EgyptSpansOverlap(shore.X0, shore.X1, nb.X0, nb.X1))
                        || (hasState && shore.Cy + state.Y1 > limit
                            && EgyptSpansOverlap(shore.Cx + state.X0, shore.Cx + state.X1, nb.X0, nb.X1)))
                        return false;
                }
            }
            return true;
        }

        private static double EgyptLandmarkOverhang(int slot, double height)
            => (slot == 0 ? 15.0 : slot == 1 ? 17.0 : 16.0) / 84.0 * height;

        private static double EgyptLandmarkCenter(int slot, double center, double width)
            => slot == 2 ? center - 2.0 / 228.0 * width : center;

        private static bool EgyptSpansOverlap(double left, double right, double nativeLeft, double nativeRight)
            => left < nativeRight && right > nativeLeft;

        private static Bounds Union(in Bounds a, in Bounds b)
            => new Bounds(Math.Min(a.X0, b.X0), Math.Min(a.Y0, b.Y0), Math.Max(a.X1, b.X1), Math.Max(a.Y1, b.Y1));

        /// <summary>One affine transform for native roots and exact native decorations.</summary>
        internal static bool TryTransformPoint(in MountIslandFrame nativeUnion, in MountIslandFrame upper,
            float scale, float x, float y, out float transformedX, out float transformedY)
        {
            transformedX = transformedY = 0f;
            if (!TryBounds(nativeUnion, out Bounds source) || !TryBounds(upper, out Bounds target)
                || !Finite(scale) || scale <= 0f || scale > 1f || !Finite(x) || !Finite(y)) return false;
            double tx = target.Cx + ((double)x - source.Cx) * scale;
            double ty = target.Cy + ((double)y - source.Cy) * scale;
            if (!Representable(tx) || !Representable(ty)) return false;
            transformedX = (float)tx;
            transformedY = (float)ty;
            return true;
        }

        internal static bool TryTransformFrame(in MountIslandFrame nativeUnion, in MountIslandFrame upper,
            float scale, in MountIslandFrame frame, out MountIslandFrame transformed)
        {
            transformed = default;
            if (!TryBounds(frame, out _)
                || !TryTransformPoint(nativeUnion, upper, scale, frame.X0, frame.Y0, out float x0, out float y0)
                || !TryTransformPoint(nativeUnion, upper, scale, frame.X1, frame.Y1, out float x1, out float y1))
                return false;
            return TryFrame(x0, y0, x1, y1, out transformed);
        }

        private static Bounds RowEnvelope(double scale, float width, float height, bool hasState, in Bounds state)
        {
            double hw = width * scale * 0.5, hh = height * scale * 0.5;
            return hasState
                ? new Bounds(Math.Min(-hw, state.X0), Math.Min(-hh, state.Y0),
                    Math.Max(hw, state.X1), Math.Max(hh, state.Y1))
                : new Bounds(-hw, -hh, hw, hh);
        }

        private static bool Fits(double scale, in Bounds usable, in Bounds native,
            float width, float height, bool hasState, in Bounds state, int count)
        {
            Bounds e = RowEnvelope(scale, width, height, hasState, state);
            return native.Width * scale <= usable.Width
                && count * e.Width + (count - 1) * PairGap + 2.0 * RowMargin <= usable.Width
                && native.Height * scale + NativeGap + e.Height + 2.0 * RowMargin <= usable.Height;
        }

        private static bool Verify(in Bounds usable, in MountIslandFrame nativeUnion,
            in MountIslandFrame upper, in MountIslandFrame band, ReadOnlySpan<MountIslandFrame> slots,
            float scale, bool hasState, in MountIslandFrame state)
        {
            if (!TryBounds(upper, out Bounds u) || !TryBounds(band, out Bounds b)
                || !Inside(u, usable) || !Inside(b, usable)
                || !TryTransformFrame(nativeUnion, upper, scale, nativeUnion, out var nativeTransformed)
                || !TryBounds(nativeTransformed, out Bounds nt) || !Inside(nt, u)
                || u.Y0 - b.Y1 < NativeGap - GapTolerance
                || Math.Abs((b.Y0 + u.Y1) * 0.5 - usable.Cy) > GapTolerance) return false;

            double firstX0 = 0.0, previousX1 = 0.0;
            for (int i = 0; i < slots.Length; i++)
            {
                if (!TryBounds(slots[i], out Bounds shore)) return false;
                Bounds envelope = OutputEnvelope(shore, hasState, state);
                if (!Inside(envelope, b)
                    || envelope.X0 < b.X0 + RowMargin - GapTolerance
                    || envelope.X1 > b.X1 - RowMargin + GapTolerance
                    || envelope.Y0 < b.Y0 + RowMargin - GapTolerance
                    || envelope.Y1 > b.Y1 - RowMargin + GapTolerance
                    || (i > 0 && envelope.X0 - previousX1 < PairGap - GapTolerance)
                    || Math.Abs(shore.Width - ((double)slots[0].X1 - slots[0].X0)) > GapTolerance
                    || Math.Abs(shore.Height - ((double)slots[0].Y1 - slots[0].Y0)) > GapTolerance) return false;
                if (i == 0) firstX0 = envelope.X0;
                previousX1 = envelope.X1;
            }
            return Math.Abs((firstX0 + previousX1) * 0.5 - usable.Cx) <= GapTolerance;
        }

        private static Bounds OutputEnvelope(in Bounds shore, bool hasState, in MountIslandFrame state)
            => hasState ? new Bounds(Math.Min(shore.X0, shore.Cx + state.X0), Math.Min(shore.Y0, shore.Cy + state.Y0),
                Math.Max(shore.X1, shore.Cx + state.X1), Math.Max(shore.Y1, shore.Cy + state.Y1)) : shore;

        private static bool Inside(in Bounds frame, in Bounds container)
            => frame.X0 >= container.X0 && frame.Y0 >= container.Y0
            && frame.X1 <= container.X1 && frame.Y1 <= container.Y1;

        private static bool TryBounds(in MountIslandFrame frame, out Bounds bounds)
        {
            bounds = new Bounds(frame.X0, frame.Y0, frame.X1, frame.Y1);
            return Finite(frame.X0) && Finite(frame.Y0) && Finite(frame.X1) && Finite(frame.Y1)
                && bounds.Width > 0.0 && bounds.Width <= float.MaxValue
                && bounds.Height > 0.0 && bounds.Height <= float.MaxValue;
        }

        private static bool TryFrame(double x0, double y0, double x1, double y1, out MountIslandFrame frame)
        {
            frame = default;
            if (!Representable(x0) || !Representable(y0) || !Representable(x1) || !Representable(y1)) return false;
            var result = new MountIslandFrame((float)x0, (float)y0, (float)x1, (float)y1);
            if (!TryBounds(result, out _)) return false;
            frame = result;
            return true;
        }

        private static float FloatAtLeast(double value)
        {
            float rounded = (float)value;
#if NETSTANDARD2_1
            return rounded < value ? MonoBclCompat.BitIncrement(rounded) : rounded;
#else
            return rounded < value ? MathF.BitIncrement(rounded) : rounded;
#endif
        }

        private static float FloatAtMost(double value)
        {
            float rounded = (float)value;
#if NETSTANDARD2_1
            return rounded > value ? MonoBclCompat.BitDecrement(rounded) : rounded;
#else
            return rounded > value ? MathF.BitDecrement(rounded) : rounded;
#endif
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool Representable(double value)
            => !double.IsNaN(value) && !double.IsInfinity(value) && value >= -float.MaxValue && value <= float.MaxValue;
    }
}
