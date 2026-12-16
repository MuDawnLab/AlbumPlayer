using AlbumPlayer.Data;
using AlbumPlayer.Media;

namespace AlbumPlayer.Tests;

/// <summary>Step 4: the numbers a cover is cut by, and the rules of the frame it is cut with.</summary>
public class CoverPlanTests {
    [Fact]
    public void The_whole_picture_stays_whole_also_at_an_odd_size() {
        var plan = CoverPlan.From(1921, 1081, CropFraction.Whole, 0);
        Assert.Equal((1921, 1081), (plan.CutWidth, plan.CutHeight));
        Assert.Equal((960.5, 540.5), (plan.MiddleX, plan.MiddleY));
        Assert.Equal((1921, 1081), (plan.Width, plan.Height));
        Assert.False(plan.Overhangs);
        Assert.Equal((1920, 1080), plan.ClipSize);        // the video's sides are even
    }

    [Fact]
    public void A_cover_is_never_longer_than_2400_and_never_bigger_than_what_was_cut() {
        var big = CoverPlan.From(3840, 2160, CropFraction.Whole, 0);
        Assert.Equal((2400, 1350), (big.Width, big.Height));
        var tall = CoverPlan.From(3000, 6000, CropFraction.Whole, 0);
        Assert.Equal((1200, 2400), (tall.Width, tall.Height));
        var part = CoverPlan.From(3840, 2160, new CropFraction(0.25, 0.25, 0.5, 0.5), 0);
        Assert.Equal((1920, 1080), (part.CutWidth, part.CutHeight));
        Assert.Equal((1920.0, 1080.0), (part.MiddleX, part.MiddleY));
        Assert.Equal((1920, 1080), (part.Width, part.Height));
    }

    [Fact]
    public void A_cut_has_even_sides_and_a_middle_on_a_whole_pixel() {
        for (int i = 1; i < 40; i++) {
            var crop = new CropFraction(0.013 * i, 0.007 * i, 0.31 + 0.011 * i, 0.27 + 0.009 * i);
            var plan = CoverPlan.From(1001 + i * 7, 777 + i * 3, crop, 0);
            Assert.Equal(0, plan.CutWidth % 2);
            Assert.Equal(0, plan.CutHeight % 2);
            Assert.Equal(Math.Round(plan.MiddleX), plan.MiddleX);
            Assert.Equal(Math.Round(plan.MiddleY), plan.MiddleY);
            // Written to the record and read back, it is the same cut: a cover changed twice does not creep.
            Assert.Equal(plan, CoverPlan.From(plan.SourceWidth, plan.SourceHeight, plan.Crop, plan.Turn));
        }
    }

    [Fact]
    public void A_turn_is_kept_in_tenths_between_minus_180_and_180() {
        Assert.Equal(-170, CoverPlan.NormalTurn(190));
        Assert.Equal(170, CoverPlan.NormalTurn(-190));
        Assert.Equal(12.3, CoverPlan.NormalTurn(12.34));
        Assert.Equal(0, CoverPlan.NormalTurn(360));
        Assert.Equal(90, CoverPlan.NormalTurn(450));
        Assert.True(CoverPlan.From(100, 100, CropFraction.Whole, 10).Turned);
        Assert.True(CoverPlan.From(100, 100, CropFraction.Whole, 10).Overhangs);
        Assert.False(CoverPlan.From(100, 100, CropFraction.Whole, 360).Turned);
        // A number that is not one (typed into the turn box) is no turn at all.
        Assert.Equal(0, CoverPlan.NormalTurn(double.NaN));
        Assert.Equal(0, CoverPlan.NormalTurn(double.PositiveInfinity));
        Assert.Equal(1, CoverShapes.Limit(double.NaN));
        var frame = new CropFrame(1600, 900);
        frame.SetRotation(double.NaN);
        frame.SetZoom(double.NaN);
        Assert.Equal(0, frame.Rotation);
        Assert.Equal(1, frame.Zoom);
    }

    [Fact]
    public void A_cut_that_reaches_past_the_picture_is_known_to() {
        Assert.True(CoverPlan.From(1000, 1000, new CropFraction(-0.25, 0, 1, 1), 0).Overhangs);
        Assert.True(CoverPlan.From(1000, 1000, new CropFraction(0, 0.5, 1, 1), 0).Overhangs);
        Assert.False(CoverPlan.From(1000, 1000, new CropFraction(0.1, 0.1, 0.8, 0.8), 0).Overhangs);
        // Nothing to cut by: the whole picture.
        Assert.Equal((1000, 1000), (CoverPlan.From(1000, 1000, default, 0).CutWidth, CoverPlan.From(1000, 1000, new CropFraction(double.NaN, 0, 1, 1), 0).CutHeight));
    }

    [Fact]
    public void Shapes_have_limits_names_and_numbers() {
        Assert.Equal(5, CoverShapes.Limit(100));
        Assert.Equal(0.2, CoverShapes.Limit(0.01));
        Assert.Equal(1.5, CoverShapes.Cells(0.75, 2), 9);
        Assert.Equal(2.25, CoverShapes.Cells(0.75, 3), 9);
        Assert.Equal(2.25, CoverShapes.Cells(0.75, 9), 9);              // three at most
        Assert.Equal(1, CoverShapes.Fill(0.75, 0.75), 9);
        Assert.Equal(0.5, CoverShapes.Fill(1.5, 0.75), 9);
        Assert.Equal("16:9", CoverShapes.Name(16.0 / 9));
        Assert.Equal("3:4", CoverShapes.Name(0.75));
        Assert.Equal("", CoverShapes.Name(0));
        Assert.Equal(16.0 / 9, CoverShapes.FromNumbers("1920", "1080"), 9);
        Assert.Equal(0, CoverShapes.FromNumbers("a", "9"));
        Assert.Equal(0, CoverShapes.FromNumbers("16", "0"));
        Assert.Equal(5, CoverShapes.FromNumbers("100", "1"));
        Assert.Equal(("16", "9"), CoverShapes.Numbers(16.0 / 9));
    }
}

public class CropFrameTests {
    [Theory]
    [InlineData(90)]
    [InlineData(-90)]
    public void Whole_after_a_quarter_turn_includes_all_four_corners_even_on_an_odd_picture(int turn) {
        var frame = new CropFrame(1921, 1081);
        frame.SetRotation(turn);
        frame.FillShape(9.0 / 16);
        var reopened = new CropFrame(1921, 1081);
        reopened.Set(frame.Fraction, frame.Rotation);
        reopened.WholePicture();
        var plan = reopened.Plan(1921, 1081);
        Assert.Equal(turn, plan.Turn);
        Assert.Equal((1081, 1921), (plan.CutWidth, plan.CutHeight));
        Assert.Equal((960.5, 540.5), (plan.MiddleX, plan.MiddleY));
        Assert.False(plan.Inside().Trimmed);
        Assert.Null(CoverTrim.Of(plan.Crop, plan.Turn, plan.Width, plan.Height));
        Assert.Equal(plan, CoverPlan.From(1921, 1081, plan.Crop, turn));
    }

    [Theory]
    [InlineData(90)]
    [InlineData(-90)]
    public void Only_choosing_a_shape_refits_the_frame_to_the_turned_picture(int turn) {
        var frame = new CropFrame(1080, 1920);
        double shape = CoverShapes.Cells(9.0 / 16, 3);
        frame.FillShape(shape);
        frame.SetZoom(2);
        var previous = frame.Fraction;
        frame.SetRotation(turn);
        Assert.Equal(previous, frame.Fraction);
        frame.FillShape(shape);
        Near(1822.5, frame.CutWidth);
        Near(1080, frame.CutHeight);
        Assert.False(frame.Plan(1080, 1920).Inside().Trimmed);
        frame.FillShape(9.0 / 16);
        Near(607.5, frame.CutWidth);
        Near(1080, frame.CutHeight);
        Assert.False(frame.Plan(1080, 1920).Inside().Trimmed);
    }

    static void Near(double expected, double actual, double within = 1e-6) => Assert.True(Math.Abs(expected - actual) <= within, $"expected {expected}, was {actual}");

    [Fact]
    public void A_new_cover_starts_as_the_whole_picture() {
        var frame = new CropFrame(1600, 900);
        Near(16.0 / 9, frame.Aspect);
        Assert.Equal(new CropFraction(0, 0, 1, 1), frame.Fraction);
        Assert.Equal(0, frame.Rotation);
        frame.SetView(840, 640);
        // Shown whole, with room for the handles around it.
        Assert.Equal(new RectD(20, 95, 800, 450), frame.Frame);
        var (scale, middle) = frame.PicturePlace();
        Near(0.5, scale);
        Assert.Equal(new PointD(420, 320), middle);
    }

    [Fact]
    public void Trying_shapes_one_after_another_stays_inside_the_picture_and_does_not_keep_shrinking() {
        var frame = new CropFrame(1600, 900);
        frame.SetAspect(1);
        Near(900, frame.CutWidth); Near(900, frame.CutHeight);
        frame.SetAspect(16.0 / 9);
        Near(1200, frame.CutWidth); Near(675, frame.CutHeight);
        for (int i = 0; i < 6; i++) { frame.SetAspect(1); frame.SetAspect(16.0 / 9); }
        Near(1200, frame.CutWidth, 1e-3);
        var r = frame.Fraction;
        Assert.True(r.X >= -1e-9 && r.Y >= -1e-9 && r.X + r.Width <= 1 + 1e-9 && r.Y + r.Height <= 1 + 1e-9);
        frame.SetAspect(100);
        Near(5, frame.Aspect);
        frame.SetAspect(0.001);
        Near(0.2, frame.Aspect);
    }

    [Fact]
    public void Filling_a_shape_takes_the_biggest_cut_of_it_inside_the_picture() {
        var frame = new CropFrame(1600, 900);
        frame.FillShape(0.75);
        Near(675, frame.CutWidth); Near(900, frame.CutHeight);
        frame.FillShape(CoverShapes.Cells(0.75, 3));
        Near(1600, frame.CutWidth); Near(1600 / 2.25, frame.CutHeight);
        frame.WholePicture();
        Assert.Equal(new CropFraction(0, 0, 1, 1), frame.Fraction);
    }

    [Fact]
    public void The_wheel_keeps_the_top_line_on_the_same_spot_of_the_picture() {
        var frame = new CropFrame(1600, 900);
        frame.SetAspect(1);
        frame.SetZoom(1.5);
        double top = frame.MiddleY - frame.CutHeight / 2, size = frame.CutHeight;
        frame.Wheel(120);
        Near(size / 1.07, frame.CutHeight, 1e-6);
        Near(top, frame.MiddleY - frame.CutHeight / 2, 1e-6);
        frame.Wheel(-240);
        Near(top, frame.MiddleY - frame.CutHeight / 2, 1e-6);

        var free = new CropFrame(1600, 900) { PinTopOnWheel = false };
        free.SetAspect(1);
        free.SetZoom(1.5);
        double middle = free.MiddleY;
        free.Wheel(120);
        Near(middle, free.MiddleY);
        // The size has its limits.
        free.SetZoom(100000);
        Near(CropFrame.MaxZoom, free.Zoom);
        free.SetZoom(0);
        Near(free.MinZoom, free.Zoom);
    }

    [Fact]
    public void An_edge_pulled_moves_with_the_pointer_and_the_opposite_edge_stays() {
        var frame = new CropFrame(1600, 900);
        frame.SetView(840, 640);                              // half a window unit for each pixel
        var edges = frame.EdgesAt(new PointD(820, 320));
        Assert.Equal(new FrameEdges(1, 0), edges);
        frame.BeginResize(edges, new PointD(820, 320));
        frame.Resize(new PointD(720, 320));                   // 100 window units = 200 pixels
        frame.EndResize();
        Near(1400, frame.CutWidth); Near(900, frame.CutHeight);
        Near(0, frame.MiddleX - frame.CutWidth / 2);          // the left edge did not move
        Near(1400.0 / 900, frame.Aspect);
        // A corner, the inside and far away.
        Assert.True(frame.EdgesAt(new PointD(frame.Frame.Right, frame.Frame.Bottom)).Corner);
        Assert.False(frame.EdgesAt(new PointD(frame.Frame.X + frame.Frame.Width / 2, frame.Frame.Y + frame.Frame.Height / 2)).Any);
        Assert.False(frame.EdgesAt(new PointD(-200, -200)).Any);
    }

    [Fact]
    public void Keep_this_shape_changes_only_the_size() {
        var frame = new CropFrame(1600, 900) { LockShape = true };
        frame.SetView(840, 640);
        frame.BeginResize(new FrameEdges(1, 0), new PointD(820, 320));
        frame.Resize(new PointD(720, 320));
        Near(16.0 / 9, frame.Aspect);
        Near(1400, frame.CutWidth); Near(787.5, frame.CutHeight);
        // The bottom edge alone: the width follows.
        frame.Reset();
        frame.BeginResize(new FrameEdges(0, 1), new PointD(420, 545));
        frame.Resize(new PointD(420, 445));
        Near(16.0 / 9, frame.Aspect);
        Near(700, frame.CutHeight); Near(700 * 16.0 / 9, frame.CutWidth, 1e-6);
    }

    [Fact]
    public void A_shape_pulled_very_near_the_grids_cell_settles_on_it() {
        var frame = new CropFrame(1000, 1000) { GridCell = 0.75 };
        frame.SetView(1040, 1040);                            // one window unit for each pixel
        frame.BeginResize(new FrameEdges(1, 0), new PointD(1020, 500));
        frame.Resize(new PointD(776, 500));                   // 756 wide: within 1.5 % of 3:4
        Assert.Equal(0.75, frame.Aspect);
        frame.Resize(new PointD(700, 500));                   // 680 wide: its own shape
        Near(0.68, frame.Aspect);
    }

    [Fact]
    public void The_frame_sticks_to_the_pictures_edge_and_lets_go_a_bit_further_out() {
        var frame = new CropFrame(1000, 1000) { SnapPixels = 20 };
        frame.SetView(1040, 1040);
        frame.SetZoom(2);                                     // 500 by 500 in the middle
        frame.BeginDrag();
        frame.Drag(-235, 0);                                  // 15 from the left edge: it sticks
        Near(250, frame.MiddleX);
        frame.Drag(10, 0);                                    // 25 away: still held (lets go at 30)
        Near(250, frame.MiddleX);
        frame.Drag(10, 0);                                    // 35 away: let go, where the pointer is
        Near(285, frame.MiddleX);

        var loose = new CropFrame(1000, 1000) { SnapPixels = 0 };
        loose.SetView(1040, 1040);
        loose.SetZoom(2);
        loose.BeginDrag();
        loose.Drag(-235, 0);
        Near(265, loose.MiddleX);
    }

    [Fact]
    public void Zooming_with_the_frame_keeps_the_frame_in_the_middle_and_moves_the_picture() {
        var frame = new CropFrame(1600, 900) { SnapPixels = 0, StillPicture = false };
        frame.SetView(840, 640);
        Assert.Equal(new RectD(20, 95, 800, 450), frame.Frame);
        frame.SetZoom(2);
        Assert.Equal(new RectD(20, 95, 800, 450), frame.Frame);     // the frame did not move: the picture got bigger
        Near(1, frame.PicturePlace().Scale);
        frame.BeginDrag();
        frame.Drag(10, 0);                                    // the picture follows the pointer
        Near(790, frame.MiddleX);
        frame.FitToWindow();                                  // does nothing here
        Assert.Equal(new RectD(20, 95, 800, 450), frame.Frame);
    }

    [Fact]
    public void A_saved_cut_comes_back_as_it_was_and_keeps_its_place_in_another_scene() {
        var frame = new CropFrame(2000, 1000);
        var saved = new CropFraction(0.1, 0.2, 0.5, 0.4);
        frame.Set(saved, 12.34);
        Near(2.5, frame.Aspect);
        Assert.Equal(12.3, frame.Rotation);
        var back = frame.Fraction;
        Near(saved.X, back.X); Near(saved.Y, back.Y); Near(saved.Width, back.Width); Near(saved.Height, back.Height);
        // The next scene of the same video, read at another size.
        frame.NewPicture(4000, 2000);
        back = frame.Fraction;
        Near(saved.X, back.X); Near(saved.Y, back.Y); Near(saved.Width, back.Width); Near(saved.Height, back.Height);
        // The plan every maker uses comes from the same numbers.
        Assert.Equal(CoverPlan.From(4000, 2000, frame.Fraction, 12.3), frame.Plan(4000, 2000));
        // Nothing saved: the whole picture.
        frame.Set(default, 0);
        Assert.Equal(new CropFraction(0, 0, 1, 1), frame.Fraction);
    }

    [Fact]
    public void Reset_can_be_undone() {
        var frame = new CropFrame(1600, 900);
        frame.SetAspect(1);
        frame.SetZoom(1.7);
        frame.SetRotation(-33.3);
        frame.BeginDrag();
        frame.Drag(40, -25);
        var before = frame.Now;
        int told = 0;
        frame.Changed += () => told++;
        frame.Reset();
        Assert.True(told > 0);
        Assert.Equal(new CropFraction(0, 0, 1, 1), frame.Fraction);
        frame.Set(before);
        Assert.Equal(before, frame.Now);
    }

    [Fact]
    public void However_it_is_pulled_turned_or_sized_the_cut_keeps_touching_the_picture() {
        var random = new Random(4);
        var frame = new CropFrame(1300, 700);
        frame.SetView(900, 700);
        for (int i = 0; i < 400; i++) {
            switch (random.Next(6)) {
                case 0: frame.SetAspect(0.1 + random.NextDouble() * 6); break;
                case 1: frame.SetRotation(random.Next(-1800, 1801) / 10.0); break;
                case 2: frame.SetZoom(random.NextDouble() * 80); break;
                case 3: frame.BeginDrag(); frame.Drag(random.Next(-5000, 5000), random.Next(-5000, 5000)); break;
                case 4: frame.Wheel(random.Next(-10, 11) * 120); break;
                default:
                    frame.BeginResize(new FrameEdges(random.Next(-1, 2), random.Next(-1, 2)), new PointD(400, 300));
                    frame.Resize(new PointD(random.Next(-2000, 3000), random.Next(-2000, 3000)));
                    frame.EndResize();
                    break;
            }
            Assert.InRange(frame.Aspect, CoverShapes.Narrowest - 1e-9, CoverShapes.Widest + 1e-9);
            Assert.InRange(frame.Zoom, frame.MinZoom - 1e-9, CropFrame.MaxZoom + 1e-9);
            Assert.True(double.IsFinite(frame.MiddleX) && double.IsFinite(frame.MiddleY) && frame.CutWidth > 0 && frame.CutHeight > 0);
            // Its middle is never further out than its own size from the picture.
            Assert.InRange(frame.MiddleX, -Math.Max(frame.CutWidth, frame.CutHeight), 1300 + Math.Max(frame.CutWidth, frame.CutHeight));
            Assert.InRange(frame.MiddleY, -Math.Max(frame.CutWidth, frame.CutHeight), 700 + Math.Max(frame.CutWidth, frame.CutHeight));
            var shown = frame.Frame;
            Assert.True(double.IsFinite(shown.X + shown.Y + shown.Width + shown.Height) && shown.Width >= 1 && shown.Height >= 1);
            var plan = frame.Plan(1300, 700);
            Assert.True(plan.Width >= 1 && plan.Height >= 1 && Math.Max(plan.Width, plan.Height) <= CoverRecord.LongestSide);
        }
    }
}

/// <summary>The text FFmpeg is given: what it does must be what our own code does.</summary>
public class FilterTextTests {
    // Works a table's expression out the way FFmpeg does: if(lt(val,N),A,B) all the way down.
    static int Evaluate(string text, int value) {
        int at = 0;
        int Node() {
            if (text.AsSpan(at).StartsWith("if(lt(val,")) {
                at += 10;
                int end = text.IndexOf(')', at);
                int limit = int.Parse(text.AsSpan(at, end - at));
                at = end + 2;                                 // "),"
                int low = Node();
                at++;                                         // ","
                int high = Node();
                at++;                                         // ")"
                return value < limit ? low : high;
            }
            int start = at;
            while (at < text.Length && char.IsAsciiDigit(text[at])) at++;
            return int.Parse(text.AsSpan(start, at - start));
        }
        int result = Node();
        Assert.Equal(text.Length, at);
        return result;
    }

    [Fact]
    public void A_table_is_handed_over_value_by_value() {
        var tables = new List<byte[]> { Light.Table(40), Light.Table(-70), Light.Table(Light.Encode(60, LightStyle.Dark)), FilterText.ToneTable(1.4), FilterText.ToneTable(0.2), FilterText.ToneTable(0) };
        var steps = new byte[256];
        for (int i = 0; i < 256; i++) steps[i] = (byte)(i / 64 * 64);
        tables.Add(steps);
        foreach (byte[] table in tables) {
            string text = FilterText.Table(table);
            Assert.DoesNotContain(' ', text);
            for (int v = 0; v < 256; v++) Assert.Equal(table[v], Evaluate(text, v));
        }
        // One value all the way: one number.
        Assert.Equal("128", FilterText.Table(FilterText.ToneTable(0)));
        Assert.Throws<ArgumentException>(() => FilterText.Table(new byte[10]));
    }

    [Fact]
    public void Only_the_steps_an_adjustment_needs_are_asked_for() {
        Assert.Empty(FilterText.Adjust(AdjustValues.None));
        Assert.Equal("null", FilterText.Chain(FilterText.Adjust(AdjustValues.None)));
        var light = FilterText.Adjust(new AdjustValues(Brightness: 30));
        Assert.Equal(2, light.Count);
        Assert.Equal("format=gbrp", light[0]);
        Assert.StartsWith("split[gjown][gjall];", light[1]);
        var tone = FilterText.Adjust(new AdjustValues(Contrast: 20, Saturation: -30));
        Assert.Equal("scale=out_color_matrix=bt601:out_range=tv", tone[0]);
        Assert.Equal("format=yuv444p", tone[1]);
        Assert.StartsWith("lutyuv=y='", tone[2]);
        Assert.Contains(":u='", tone[2]);
        Assert.Contains(":v='", tone[2]);
        Assert.Equal("scale=in_color_matrix=bt601:in_range=tv", tone[3]);
        Assert.Equal("format=gbrp", tone[4]);
        // Nothing a GPL build alone has is ever asked for.
        string all = FilterText.Chain(FilterText.Adjust(new AdjustValues(30, 20, -30, 40, 50)));
        Assert.DoesNotContain("eq=", all);
        Assert.Contains("colortemperature=", all);
        Assert.Contains("unsharp=", all);
    }

    [Fact]
    public void A_cut_is_given_in_the_plans_own_whole_numbers() {
        var whole = CoverPlan.From(1920, 1080, CropFraction.Whole, 0);
        Assert.Empty(FilterText.Cut(whole, 1920, 1080));
        Assert.Equal(["scale=2400:1350:flags=bicubic"], FilterText.Cut(CoverPlan.From(3840, 2160, CropFraction.Whole, 0), 2400, 1350));
        var inside = CoverPlan.From(1920, 1080, new CropFraction(0.25, 0.25, 0.5, 0.5), 0);
        Assert.Equal(["crop=960:540:480:270:exact=1"], FilterText.Cut(inside, 960, 540));
        Assert.Equal(["crop=960:540:480:270:exact=1", "scale=480:270:flags=bicubic"], FilterText.Cut(inside, 480, 270));
        // Past the picture's left edge: black is put around it first, so the cut's middle is the middle.
        var past = CoverPlan.From(1000, 1000, new CropFraction(-0.25, 0, 1, 1), 0);
        Assert.Equal(["pad=1500:1000:500:0:black", "crop=1000:1000:exact=1"], FilterText.Cut(past, 1000, 1000));
        var turned = FilterText.Cut(CoverPlan.From(1000, 1000, new CropFraction(0.25, 0.25, 0.5, 0.5), 90), 500, 500);
        Assert.Equal(2, turned.Count);
        Assert.StartsWith("pad=1000:1000:0:0:black", turned[0]);
        Assert.StartsWith("rotate=1.5707963267948966:ow=500:oh=500:c=black", turned[1]);
    }

    [Fact]
    public void The_encoders_get_what_they_take() {
        Assert.Equal("bt709", FilterText.MatrixFor(1280, 720));
        Assert.Equal("bt709", FilterText.MatrixFor(700, 1000));
        Assert.Equal("bt601", FilterText.MatrixFor(854, 480));
        Assert.Equal("bt601", FilterText.MatrixFor(720, 576));
        Assert.Equal("format=nv12", FilterText.ForH264(1920, 1080)[^1]);
        string hardware = H264.Arguments(H264Encoder.MediaFoundationHardware, 50, 1920, 1080, 30);
        Assert.Contains("-c:v h264_mf -hw_encoding 1 -rate_control quality -quality 50 -g 60", hardware);
        Assert.Contains("-colorspace bt709", hardware);
        // Under HD size: BT.601 by the name the encoder option knows ("bt601" is refused, and with it the file).
        foreach (var encoder in H264.Order) {
            string small = H264.Arguments(encoder, 50, 854, 480, 25);
            Assert.Contains("-colorspace smpte170m", small);
            Assert.DoesNotContain("bt601", small);
            Assert.Contains("-g 50", small);
        }
        // Windows' encoder leaves the note about the matrix out of the file: it is written in after it.
        Assert.Contains("-bsf:v h264_metadata=matrix_coefficients=1:video_full_range_flag=0", hardware);
        Assert.Contains("h264_metadata=matrix_coefficients=6:", H264.Arguments(H264Encoder.MediaFoundationSoftware, 50, 854, 480, 25));
        // A video that does not say its matrix is read as the player reads it, in the step that reads the colors.
        Assert.Equal(["scale", "format=gbrp"], FilterText.ToRgb(null));
        Assert.Equal(["scale=in_color_matrix=bt709", "format=gbrp"], FilterText.ToRgb("bt709"));
        Assert.Equal("scale=in_color_matrix=bt709:out_color_matrix=bt601:out_range=tv", FilterText.ForH264(640, 360, "bt709")[0]);
        Assert.Equal("scale=out_color_matrix=bt709:out_range=tv", FilterText.ForH264(1920, 1080)[0]);
        var whole = CoverPlan.From(1920, 1080, CropFraction.Whole, 0);
        Assert.Equal("scale=in_color_matrix=bt709:out_color_matrix=bt709:out_range=tv,format=nv12", ClipMaker.ChainFor(whole, AdjustValues.None, "bt709"));
        Assert.StartsWith("scale=in_color_matrix=bt709,format=gbrp,format=gbrp,split[gjown]", ClipMaker.ChainFor(whole, new AdjustValues(Brightness: 10), "bt709"));
        Assert.EndsWith(",scale=out_color_matrix=bt709:out_range=tv,format=nv12", ClipMaker.ChainFor(whole, new AdjustValues(Brightness: 10), "bt709"));
        Assert.Contains("-hw_encoding 0", H264.Arguments(H264Encoder.MediaFoundationSoftware, 70, 1920, 1080, 0));
        Assert.Contains("-c:v libopenh264 -b:v ", H264.Arguments(H264Encoder.OpenH264, 50, 1920, 1080, 30));
        Assert.Throws<ArgumentOutOfRangeException>(() => H264.Arguments(H264Encoder.None, 50, 1920, 1080, 30));
        Assert.Equal(90, H264.QualityForCrf(17));
        Assert.Equal(70, H264.QualityForCrf(25));
        Assert.InRange(H264.QualityForCrf(20), 82, 83);
        Assert.Equal([H264Encoder.MediaFoundationSoftware, H264Encoder.OpenH264], H264Chooser.After(H264Encoder.MediaFoundationHardware));
        Assert.Empty(H264Chooser.After(H264Encoder.OpenH264));
    }

    [Fact]
    public void A_new_file_takes_a_name_nothing_has_and_never_writes_over_what_is_there() {
        using var temp = new TempFolder();
        File.WriteAllText(temp.File("cat_cover.jpg"), "someone's own file");
        string first = Pictures.ReserveName(temp.Path, "cat_cover", ".jpg"), second = Pictures.ReserveName(temp.Path, "cat_cover", ".jpg");
        Assert.Equal("cat_cover (2).jpg", Path.GetFileName(first));
        Assert.Equal("cat_cover (3).jpg", Path.GetFileName(second));
        Assert.Equal("someone's own file", File.ReadAllText(temp.File("cat_cover.jpg")));
        // The name is held from the moment it is given (an empty file is there), also for savers asking at once.
        Assert.True(File.Exists(first) && new FileInfo(first).Length == 0);
        var names = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(0, 40, _ => names.Add(Pictures.ReserveName(temp.Path, "dog", ".jpg")));
        Assert.Equal(40, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        using (var picture = Pictures.MadeUp(64, 48, 2)) Pictures.SaveJpeg(picture, first);
        Assert.True(new FileInfo(first).Length > 100);
        Assert.Equal("new.jpg", Path.GetFileName(Pictures.ReserveName(temp.File("made on the way"), "new", ".jpg")));
    }

    [Fact]
    public void A_saved_cover_is_read_at_the_eighth_that_is_not_smaller_than_asked() {
        Assert.Equal(0.25f, TileSupply<object>.EighthAtOrAbove(449f / 2400));     // the nearest eighth would have been 300 pixels
        Assert.Equal(0.125f, TileSupply<object>.EighthAtOrAbove(300f / 2400));
        Assert.Equal(0.25f, TileSupply<object>.EighthAtOrAbove(0.126f));
        Assert.Equal(1f, TileSupply<object>.EighthAtOrAbove(0.99f));
        Assert.Equal(1f, TileSupply<object>.EighthAtOrAbove(3f));
        Assert.Equal(0.125f, TileSupply<object>.EighthAtOrAbove(0.001f));
        using var temp = new TempFolder();
        using (var big = Pictures.MadeUp(2400, 1350, 5)) Pictures.SaveJpeg(big, temp.File("cover.jpg"));
        foreach (int side in new[] { 120, 300, 301, 449, 600, 601, 1200, 2399, 2400, 5000 }) {
            using var read = TileSupply<object>.ReadSaved(temp.File("cover.jpg"), side, out int full);
            Assert.NotNull(read);
            Assert.Equal(2400, full);
            Assert.True(Math.Max(read!.Width, read.Height) >= Math.Min(side, 2400), $"asked {side}, got {read.Width} by {read.Height}");
        }
    }
}

/// <summary>Tags, the order of covers, the guard for what is being worked on, and where new files go.</summary>
public class TagAndOrderTests {
    static CoverRecord Cover(long id, double? rank = null, double? scene = null, string outside = "") =>
        new() { Id = id, ItemId = 1, Width = 100, Height = 100, Rank = rank, SceneMs = scene, OutsidePicture = outside };

    [Fact]
    public void Tags_are_compared_like_file_names_and_keep_their_first_spelling() {
        var tags = new TagTable(["Dog"], [(1, "dog"), (2, "DOG"), (1, "a10"), (1, "a9"), (1, "dog")]);
        Assert.Equal(2, tags.CountOf("dog"));
        Assert.Equal("Dog", tags.SpellingOf("dOg"));
        Assert.True(tags.Carries(2, "dog"));
        Assert.False(tags.Carries(3, "dog"));
        Assert.Equal(3, tags.Of(1).Count);
        Assert.True(tags.Of(1).ToList().IndexOf("a9") < tags.Of(1).ToList().IndexOf("a10"));      // by name, numbers as numbers
        Assert.Empty(tags.Of(0));
        Assert.Empty(tags.Of(99));
        Assert.Equal([1L, 2L], tags.ItemsWithAny(["DOG", "nothing"]).Order());
        Assert.True(TagTable.Empty.IsEmpty);
    }

    [Fact]
    public void A_change_to_the_tags_makes_a_new_table() {
        var tags = TagTable.Empty.With([1, 2], "dog").With([2], "cat");
        Assert.Equal(2, tags.CountOf("dog"));
        var off = tags.Without([1, 2], "DOG");
        Assert.True(off.Has("dog"));                          // the tag stays, also with nothing carrying it
        Assert.Equal(0, off.CountOf("dog"));
        Assert.Equal(2, tags.CountOf("dog"));                 // the table before did not change
        var gone = tags.Removed("Dog");
        Assert.False(gone.Has("dog"));
        Assert.Equal(["cat"], gone.Of(2));
        // Renamed to a name that is another tag's: the two become one.
        var one = tags.Renamed("dog", "CAT");
        Assert.False(one.Has("dog"));
        Assert.Equal(2, one.CountOf("cat"));
        Assert.Equal("cat", one.SpellingOf("CAT"));
        Assert.Equal(["cat"], one.Of(2));
        // Renamed to itself in other letters: only the spelling changes.
        var loud = tags.Renamed("dog", "DOG");
        Assert.Equal("DOG", loud.SpellingOf("dog"));
        Assert.Equal(2, loud.CountOf("dog"));
    }

    [Fact]
    public void A_typed_tag_is_cleaned_before_it_is_kept() {
        Assert.Equal("dog", TagTable.Clean("  #dog\t\n "));
        Assert.Equal("my dog", TagTable.Clean("my\tdog"));
        Assert.Equal("", TagTable.Clean("##"));
        Assert.Equal("", TagTable.Clean(null));
        Assert.Equal(60, TagTable.Clean(new string('가', 80)).Length);
    }

    [Fact]
    public void Covers_are_ordered_by_their_place_then_outside_pictures_then_scene_time() {
        var sorted = CoverOrder.Sort([Cover(1, scene: 9000), Cover(2, scene: 1000), Cover(3, outside: "made.png"), Cover(4, rank: 1, scene: 50000), Cover(5)]);
        Assert.Equal([4L, 1L, 2L, 3L, 5L], sorted.Select(c => c.Id));   // once one was put somewhere, the others follow in the order they were made
        Assert.Equal([3L, 2L, 1L], CoverOrder.Sort([Cover(1, scene: 9000), Cover(2, scene: 1000), Cover(3, outside: "made.png")]).Select(c => c.Id));
        Assert.Equal([1L, 2L, 5L], CoverOrder.Sort([Cover(1, scene: 9000), Cover(2, scene: 1000), Cover(5)]).Select(c => c.Id));   // not every scene is known
    }

    [Fact]
    public void Moving_a_cover_gives_every_cover_of_the_original_a_place() {
        var shown = new[] { Cover(10), Cover(11), Cover(12) };
        Assert.Equal([(12L, 1.0), (10L, 2.0), (11L, 3.0)], CoverOrder.Moved(shown, 12, int.MinValue));
        Assert.Equal([(10L, 1.0), (12L, 2.0), (11L, 3.0)], CoverOrder.Moved(shown, 11, 1));
        Assert.Equal([(11L, 1.0), (10L, 2.0), (12L, 3.0)], CoverOrder.Moved(shown, 11, -1));
        Assert.Null(CoverOrder.Moved(shown, 10, -1));          // already first
        Assert.Null(CoverOrder.Moved(shown, 12, 1));           // already last
        Assert.Null(CoverOrder.Moved(shown, 10, int.MinValue));
        Assert.Null(CoverOrder.Moved(shown, 99, 1));           // not one of them
    }

    [Fact]
    public void A_preview_allows_the_bin_but_still_protects_the_files_and_an_editor_takes_precedence() {
        var guard = new EditGuard();
        using var preview = guard.Take("", 7, allowsCoverBin: true);
        Assert.True(guard.HoldsCover(7));
        Assert.False(guard.BlocksCoverBin(7));
        using (guard.Take("", 7)) Assert.True(guard.BlocksCoverBin(7));
        Assert.False(guard.BlocksCoverBin(7));
        Assert.True(guard.HoldsCover(7));
    }

    [Fact]
    public void What_is_being_worked_on_is_held_until_the_work_lets_go() {
        var guard = new EditGuard();
        int told = 0;
        guard.Changed += () => told++;
        Assert.False(guard.Any);
        var hold = guard.Take(@"E:\Clips\Long.mp4", coverId: 7, what: "making a cover");
        Assert.True(guard.Any);
        Assert.True(guard.Holds(@"e:\clips\LONG.MP4"));
        Assert.False(guard.Holds(@"E:\Clips\Other.mp4"));
        Assert.True(guard.HoldsUnder(@"E:\Clips"));
        Assert.True(guard.HoldsUnder(@"E:\"));
        Assert.False(guard.HoldsUnder(@"E:\Cli"));
        Assert.True(guard.HoldsCover(7));
        Assert.False(guard.HoldsCover(0));
        Assert.Equal("making a cover", guard.HolderOf(@"E:\Clips\Long.mp4")!.What);
        var (free, held) = guard.Split([@"E:\Clips\Long.mp4", @"E:\Clips\a.jpg", @"E:\b.jpg"]);
        Assert.Equal(1, held);
        Assert.Equal([@"E:\Clips\a.jpg", @"E:\b.jpg"], free);
        // Two pieces of work on the same file: it is free when both are done.
        var second = guard.Take(@"E:\Clips\Long.mp4");
        hold.Dispose();
        hold.Dispose();
        Assert.True(guard.Holds(@"E:\Clips\Long.mp4"));
        Assert.False(guard.HoldsCover(7));
        second.Dispose();
        Assert.False(guard.Any);
        Assert.Equal(4, told);
        // Only a cover held (its original is not known): no file is.
        using var cover = guard.Take("", coverId: 9);
        Assert.True(guard.HoldsCover(9));
        Assert.False(guard.Holds(""));
        Assert.False(guard.HoldsUnder(@"E:\"));
    }

    [Fact]
    public void A_new_file_goes_where_the_setting_says_under_a_name_that_tells_what_it_is() {
        Assert.Equal(@"E:\P", NewFiles.FolderFor(@"E:\P\a.mp4", AppSettings.NewFileBeside, @"C:\T"));
        Assert.Equal(@"C:\T", NewFiles.FolderFor(@"E:\P\a.mp4", AppSettings.NewFileTogether, @"C:\T"));
        Assert.Equal(@"E:\P\" + NewFiles.SubfolderName, NewFiles.FolderFor(@"E:\P\a.mp4", AppSettings.NewFileSubfolder, @"C:\T"));
        Assert.Equal(@"E:\P\" + NewFiles.SubfolderName, NewFiles.FolderFor(@"E:\P\a.mp4", "something else", @"C:\T"));
        Assert.Equal("a.b_01-02-03.456_cover", NewFiles.StemFor("a.b.mp4", 3723456.0, "_cover"));
        Assert.Equal("p_cover", NewFiles.StemFor("p.jpg", null, "_cover"));
        Assert.Equal("clip_00-00-00.000_x", NewFiles.StemFor("clip.mkv", -5, "_x"));
        Assert.True(NewFiles.StemFor(new string('a', 300) + ".jpg", null, "_cover").Length <= 130);
    }

    [Fact]
    public void A_page_of_tags_and_the_cover_bin_are_places_like_the_others() {
        var place = Place.Tagged(["dog", "#cat", " ", "DOG"]);
        Assert.Equal(PlaceKind.Tagged, place.Kind);
        Assert.Equal(["dog", "cat"], place.Tags);
        Assert.True(place.Gathers);
        Assert.Equal("tag|dog\tcat", place.ToStored());
        Assert.Equal(place, Place.Parse(place.ToStored()));
        Assert.Contains("dog, cat", place.Title);
        Assert.Equal(Place.CoverBin, Place.Parse(Place.CoverBin.ToStored()));
        Assert.True(Place.CoverBin.Gathers);
        Assert.Equal(Place.Tagged(["dog"]), Place.FromTyped("#dog"));
        Assert.Equal(Place.Tagged(["dog", "cat"]), Place.FromTyped("#dog#cat"));
        Assert.Equal(Place.CoverBin, Place.FromTyped(PlaceTexts.CoverBin.Ko));
        Assert.Equal(Place.CoverBin, Place.FromTyped(PlaceTexts.CoverBin.En));
        Assert.Empty(Place.Covered.Tags);
        // Both are pages of the app's own, and what the address bar says of them can be typed back in.
        Assert.True(place.IsCollection && Place.CoverBin.IsCollection);
        Assert.Equal(place, Place.FromTyped(place.AddressText));
        Assert.Equal(Place.Tagged(["my dog", "cat"]), Place.FromTyped(Place.Tagged(["my dog", "cat"]).AddressText));
        Assert.Equal(Place.CoverBin, Place.FromTyped(Place.CoverBin.AddressText));
        // A # inside a tag's name is written twice, so the name stays one tag when it is typed back.
        var sharp = Place.Tagged(["C#", "trip#spring", "dog"]);
        Assert.Equal(PlaceTexts.Own.Now + "\\#C###trip##spring#dog", sharp.AddressText);
        Assert.Equal(sharp, Place.FromTyped(sharp.AddressText));
        Assert.Equal(["C#", "trip#spring", "dog"], Place.FromTyped(sharp.AddressText)!.Tags);
        Assert.Equal(Place.Tagged(["C"]), Place.FromTyped("#C#"));
        Assert.Null(Place.Parse("tag|"));
    }

    [Fact]
    public void The_search_looks_in_names_and_tags_and_with_a_hash_in_tags_only() {
        var table = new VolumeTable([new VolumeRecord { Id = 1, Serial = 1, TotalBytes = 1, FileSystem = "NTFS" }],
            [new MountedVolume { Letter = "E", Serial = 1, TotalBytes = 1, FileSystem = "NTFS" }]);
        var items = new[] { new ItemRecord { Id = 7, Place = new StoredPath(1, @"\P\long.mp4") }, new ItemRecord { Id = 8, Place = new StoredPath(1, @"\P\plain.jpg") } };
        var covers = new[] { new CoverRecord { Id = 1, ItemId = 7, Width = 16, Height = 9, SceneMs = 100 }, new CoverRecord { Id = 2, ItemId = 7, Width = 16, Height = 9, SceneMs = 200 } };
        var model = new LibraryModel(table, [], items, covers, new TagTable(["Dog", "empty"], [(7, "Dog"), (8, "cat")]));
        FileEntry File(string name) => new() { Name = name, Size = 1, ModifiedFt = 1, Kind = FileKinds.Of(name) };
        var tiles = TileComposer.Compose([new FolderListing { Path = @"E:\P", Files = [File("dog.jpg"), File("long.mp4"), File("plain.jpg"), File("z.png")] }], model);
        // Every cover of an original carries its tags; an original without a cover does too.
        Assert.Equal(["Dog"], tiles.Single(t => t.Cover?.Id == 2).Tags);
        Assert.Equal(["cat"], tiles.Single(t => t.Name == "plain.jpg").Tags);
        Assert.Empty(tiles.Single(t => t.Name == "dog.jpg").Tags);
        var session = new ViewSession(tiles);
        List<string> Found(string search) => session.Apply(new ViewQuery { Search = search }).Tiles.Select(t => t.Name).ToList();
        Assert.Equal(["dog.jpg", "long.mp4", "long.mp4"], Found("dog"));
        Assert.Equal(["long.mp4", "long.mp4"], Found("#dog"));
        Assert.Equal(["long.mp4", "long.mp4", "plain.jpg"], Found("#"));
        Assert.Empty(Found("#png"));
        Assert.Equal(["z.png"], Found("png"));
    }

    [Fact]
    public void The_model_knows_the_cover_bin_and_what_is_hidden() {
        var table = new VolumeTable([], []);
        CoverRecord C(long id, bool hidden = false, long trashed = 0) => new() { Id = id, ItemId = 1, Width = 10, Height = 10, Hidden = hidden, TrashedUtc = trashed };
        var model = new LibraryModel(table, [], [new ItemRecord { Id = 1, Place = new StoredPath(StoredPath.NoVolume, @"\\nas\a.mp4") }],
            [C(1), C(2, hidden: true), C(3, trashed: 50), C(4, trashed: 90), C(5, hidden: true, trashed: 70)]);
        Assert.Equal([4L, 5L, 3L], model.TrashedCovers().Select(c => c.Id));      // the last one thrown away first
        Assert.Equal(1, model.HiddenCoversOf(1));
        Assert.Equal(3, model.Cover(3)!.Id);
        Assert.Null(model.Cover(99));
        Assert.Null(model.Cover(0));
        var changed = model.WithCovers([C(3), C(6)]);
        Assert.Equal([4L, 5L], changed.TrashedCovers().Select(c => c.Id));
        Assert.Equal([1L, 3L, 6L], changed.ShownCoversOf(1).Select(c => c.Id));
        Assert.Equal(5, model.CoverCount);                     // the model before did not change
        var fewer = changed.WithoutCovers([4, 5]);
        Assert.Empty(fewer.TrashedCovers());
        Assert.Equal(4, fewer.CoverCount);
        Assert.True(fewer.WithTags(TagTable.Empty.With([1], "x")).Tags.Carries(1, "x"));
    }

    [Fact]
    public void The_settings_of_covers_keep_to_their_limits() {
        var settings = SettingsSnapshot.Empty;
        Assert.Equal(5, settings.Get(AppSettings.ClipSeconds));
        Assert.True(settings.Get(AppSettings.HoverPlay));
        Assert.False(settings.Get(AppSettings.CoverTimes));
        Assert.Equal(20, settings.Get(AppSettings.SnapPixels));
        Assert.True(settings.Get(AppSettings.PinTopOnWheel));
        foreach (var setting in new SettingDef[] { AppSettings.ClipSeconds, AppSettings.HoverPlay, AppSettings.CoverTimes, AppSettings.SnapPixels, AppSettings.PinTopOnWheel })
            Assert.Contains(setting, AppSettings.All);
    }
}

/// <summary>What step 4 writes into the records.</summary>
public class CoverRecordsTests {
    static async Task<LibraryStore> Open(TempFolder temp) {
        var store = new LibraryStore(temp.File("library.sqlite"));
        Assert.Equal(DbOpenState.Ready, await store.Opened);
        return store;
    }

    static async Task Close(LibraryStore store) { store.Close(); await store.Closed; }

    [Fact]
    public async Task A_changed_cover_is_written_whole_and_read_back() {
        using var temp = new TempFolder();
        var store = await Open(temp);
        var item = await store.EnsureItem(new ItemRecord { Place = new StoredPath(StoredPath.NoVolume, @"\\nas\a.mp4") });
        var cover = await store.AddCover(new CoverRecord { ItemId = item.Id, Width = 1600, Height = 900, SceneMs = 1500 });
        var changed = cover with {
            Width = 900, Height = 1200, SceneMs = 2750.5, Crop = new CropFraction(0.1, 0.2, 0.3, 0.4), Rotation = -12.3,
            Adjust = new AdjustValues(10, -20, 30, -40, 50), Revision = 2, HasClip = false, ClipMs = 0,
        };
        Assert.NotNull(await store.UpdateCover(changed));
        Assert.Null(await store.UpdateCover(changed with { Id = 9999 }));
        // The few seconds of video of the cover as it was before are not noted on the cover as it is now.
        Assert.False(await store.SetClip(cover.Id, 1, true, 3000));
        Assert.True(await store.SetClip(cover.Id, 2, true, 2960));
        Assert.True(await store.NoteItemFacts(item.Id, 3840, 2160, 61000));
        Assert.True(await store.NoteItemFacts(item.Id, 3840, 2160, 0));             // a length not known leaves the one that is
        await Close(store);

        store = await Open(temp);
        var read = (await store.LoadCovers()).Single();
        Assert.Equal((900, 1200, 2750.5, -12.3, 2, true, 2960), (read.Width, read.Height, read.SceneMs, read.Rotation, read.Revision, read.HasClip, read.ClipMs));
        Assert.Equal(new CropFraction(0.1, 0.2, 0.3, 0.4), read.Crop);
        Assert.Equal(new AdjustValues(10, -20, 30, -40, 50), read.Adjust);
        var again = (await store.LoadItems()).Single();
        Assert.Equal((3840, 2160, 61000L), (again.Width, again.Height, again.DurationMs));
        await Close(store);
    }

    [Fact]
    public async Task Covers_are_hidden_binned_ordered_and_deleted_for_good() {
        using var temp = new TempFolder();
        var store = await Open(temp);
        var item = await store.EnsureItem(new ItemRecord { Place = new StoredPath(StoredPath.NoVolume, @"\\nas\a.mp4") });
        var ids = new List<long>();
        for (int i = 0; i < 4; i++) ids.Add((await store.AddCover(new CoverRecord { ItemId = item.Id, Width = 10, Height = 10, SceneMs = i * 1000 })).Id);
        Assert.Equal(2, await store.MarkCovers([ids[0], ids[1]], hidden: true));
        Assert.Equal(1, await store.MarkCovers([ids[0]], hidden: false));
        Assert.Equal(1, await store.MarkCovers([ids[2]], trashedUtc: 777));
        await store.SetCoverRanks([(ids[3], 1), (ids[0], 2)]);
        var covers = (await store.LoadCovers()).ToDictionary(c => c.Id);
        Assert.False(covers[ids[0]].Hidden);
        Assert.True(covers[ids[1]].Hidden);
        Assert.Equal(777, covers[ids[2]].TrashedUtc);
        Assert.Equal((1.0, 2.0, null), (covers[ids[3]].Rank, covers[ids[0]].Rank, covers[ids[1]].Rank));
        // Out of the bin again, and back to the automatic order.
        Assert.Equal(1, await store.MarkCovers([ids[2]], trashedUtc: 0));
        await store.SetCoverRanks([(ids[3], null)]);
        covers = (await store.LoadCovers()).ToDictionary(c => c.Id);
        Assert.Equal(0, covers[ids[2]].TrashedUtc);
        Assert.Null(covers[ids[3]].Rank);
        Assert.Equal(2, await store.DeleteCovers([ids[0], ids[1], 9999]));
        Assert.Equal([ids[2], ids[3]], (await store.LoadCovers()).Select(c => c.Id).Order());
        await Close(store);
    }

    [Fact]
    public async Task Tags_are_put_on_taken_off_renamed_joined_and_forgotten() {
        using var temp = new TempFolder();
        var store = await Open(temp);
        var a = await store.EnsureItem(new ItemRecord { Place = new StoredPath(StoredPath.NoVolume, @"\\nas\a.jpg") });
        var b = await store.EnsureItem(new ItemRecord { Place = new StoredPath(StoredPath.NoVolume, @"\\nas\b.jpg") });
        await store.TagItems([a.Id, b.Id], "dog");
        await store.TagItems([a.Id], "DOG");                   // the same tag, written once
        await store.TagItems([b.Id], "cat");
        var (names, pairs) = await store.LoadTags();
        Assert.Equal(["dog", "cat"], names);
        Assert.Equal(3, pairs.Count);
        await store.UntagItems([a.Id], "Dog");
        (names, pairs) = await store.LoadTags();
        Assert.Equal(2, names.Count);
        Assert.Equal([(b.Id, "cat"), (b.Id, "dog")], pairs.OrderBy(p => p.Tag));
        await store.UntagItems([b.Id], "dog");                 // carried by nothing: the tag is still there
        Assert.Contains("dog", (await store.LoadTags()).Names);
        await store.TagItems([a.Id], "dog");
        // Renamed to a name that is taken: the two become one, and nothing is carried twice.
        await store.TagItems([a.Id], "cat");
        await store.RenameTag("dog", "Cat");
        (names, pairs) = await store.LoadTags();
        Assert.Equal(["cat"], names);
        Assert.Equal([(a.Id, "cat"), (b.Id, "cat")], pairs.OrderBy(p => p.ItemId));
        await store.RenameTag("cat", "kitten");
        Assert.Equal(["kitten"], (await store.LoadTags()).Names);
        await store.RenameTag("nothing", "x");
        await store.RenameTag("kitten", " ");
        Assert.Equal(["kitten"], (await store.LoadTags()).Names);
        await Close(store);

        store = await Open(temp);
        var table = new TagTable((await store.LoadTags()).Names, (await store.LoadTags()).Pairs);
        Assert.Equal(2, table.CountOf("KITTEN"));
        await store.DeleteTag("Kitten");
        (names, pairs) = await store.LoadTags();
        Assert.Empty(names);
        Assert.Empty(pairs);
        await Close(store);
    }
}
