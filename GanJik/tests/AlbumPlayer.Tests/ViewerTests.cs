using System.Text;
using AlbumPlayer.Media.Mpv;

namespace AlbumPlayer.Tests;

/// <summary>The large view's arithmetic: where the picture sits, turned, zoomed and moved.</summary>
public class ViewMathTests {
    static readonly SizeD Room = new(1600, 1000);
    const double Wide = 16 / 9.0;
    static ViewLayout View(ViewPose? pose = null, double aspect = Wide) => new(Room, aspect, pose ?? ViewPose.Plain);

    static void Near(double want, double got, double within = 0.001) => Assert.True(Math.Abs(want - got) <= within, $"wanted {want}, got {got}");

    [Fact]
    public void A_picture_fits_whole_inside_the_room() {
        Assert.Equal(new SizeD(1600, 900), ViewLayout.Fit(Wide, Room));
        var tall = ViewLayout.Fit(9 / 16.0, Room);
        Near(562.5, tall.Width);
        Near(1000, tall.Height);
        Assert.Equal(default, ViewLayout.Fit(0, Room));
        Assert.False(new ViewLayout(default, Wide, ViewPose.Plain).HasPicture);
    }

    [Fact]
    public void Turned_a_quarter_the_box_swaps_its_sides_and_the_picture_shrinks_to_fit() {
        var box = ViewLayout.TurnedBox(new SizeD(1600, 900), 90);
        Near(900, box.Width);
        Near(1600, box.Height);
        Near(0.625, View(new ViewPose(Rotation: 90)).LeastZoom);
        Near(1, View().LeastZoom);
    }

    [Fact]
    public void At_the_circle_zoom_no_corner_leaves_the_room_at_any_angle() {
        double zoom = View().CircleZoom;
        Assert.True(zoom < 1);
        for (int angle = 0; angle < 360; angle += 7) {
            var layout = View(new ViewPose(angle, zoom));
            Assert.False(layout.Overflows, "at " + angle + "°");
            // Every corner of the turned picture is inside the room.
            foreach (var corner in new[] { new PointD(0, 0), new PointD(1, 0), new PointD(1, 1), new PointD(0, 1) }) {
                var at = layout.ToScreen(corner);
                Assert.True(at.X >= -0.01 && at.X <= Room.Width + 0.01 && at.Y >= -0.01 && at.Y <= Room.Height + 0.01, $"corner {corner} at {angle}° is at {at}");
            }
        }
    }

    [Fact]
    public void Zooming_keeps_the_spot_under_the_pointer_where_it_is() {
        var layout = View();
        var spot = new PointD(400, 300);
        var on = layout.ToPicture(spot);
        var zoomed = layout with { Pose = layout.Zoomed(2, spot) };
        Near(2, zoomed.Pose.Zoom);
        var after = zoomed.ToScreen(on);
        Near(spot.X, after.X);
        Near(spot.Y, after.Y);
    }

    [Fact]
    public void The_zoom_stays_between_what_fits_and_the_most_and_snaps_to_one() {
        Near(1, View().Zoomed(0.2).Zoom);
        Near(ViewLayout.MaxZoom, View().Zoomed(100).Zoom);
        Near(1, View(new ViewPose(Zoom: 2)).Zoomed(1.02).Zoom);
        // A picture made small for turning may be made bigger again, and not smaller still.
        var small = View(new ViewPose(30, 0.5));
        Near(0.5, small.Zoomed(0.3).Zoom);
        Near(0.8, small.Zoomed(0.8).Zoom);
    }

    [Fact]
    public void A_drag_moves_the_picture_only_as_far_as_it_sticks_out() {
        var still = View().Moved(300, 200);
        Near(0, still.PanX);
        Near(0, still.PanY);
        var zoomed = View(new ViewPose(Zoom: 2));
        var far = zoomed with { Pose = zoomed.Moved(5000, -5000) };
        Near(800, far.PanPixels.X);
        Near(-400, far.PanPixels.Y);
    }

    [Fact]
    public void The_player_is_told_the_zoom_as_a_power_of_two_and_the_turned_picture() {
        var plain = View().ForPlayer();
        Near(0, plain.Zoom);
        Assert.False(plain.Turned);
        Near(1, View(new ViewPose(Zoom: 2)).ForPlayer().Zoom);
        // Turned, the player neither fits nor moves anything: the shader is told how big the picture is and where its middle is.
        var quarter = View(new ViewPose(90, 0.625)).ForPlayer();
        Assert.True(quarter.Turned);
        Near(0, quarter.Zoom);
        Near(0, quarter.Cos);
        Near(1, quarter.Sin);
        Near(1000, quarter.PictureWidth);
        Near(562.5, quarter.PictureHeight);
        var more = View(new ViewPose(20, 1.5, 0.1, -0.05)).ForPlayer();
        Near(0, more.Zoom); Near(0, more.PanX); Near(0, more.PanY);
        Near(2400, more.PictureWidth); Near(1350, more.PictureHeight); Near(0.1, more.ShiftX); Near(-0.05, more.ShiftY);
        // A video that says it lies on its side is turned by the player after the shaders.
        var side = more.ForStored(90);
        Near(1350, side.PictureWidth); Near(2400, side.PictureHeight); Near(-0.05, side.ShiftX); Near(-0.1, side.ShiftY);
        var head = more.ForStored(180);
        Near(2400, head.PictureWidth); Near(-0.1, head.ShiftX); Near(0.05, head.ShiftY);
        var other = more.ForStored(270);
        Near(1350, other.PictureWidth); Near(0.05, other.ShiftX); Near(0.1, other.ShiftY);
        Assert.Equal(PlayerPlacement.Plain, new ViewLayout(Room, 0, ViewPose.Plain).ForPlayer());
    }

    [Fact]
    public void What_shows_is_the_whole_picture_until_it_is_zoomed_in() {
        var whole = View().VisibleCrop();
        Near(0, whole.X); Near(0, whole.Y); Near(1, whole.Width); Near(1, whole.Height);
        var half = View(new ViewPose(Zoom: 2)).VisibleCrop();
        Near(0.25, half.X); Near(0.5, half.Width);
        Near(1000 / 1800.0, half.Height);
        Near((1 - 1000 / 1800.0) / 2, half.Y);
        // Moved to the right edge of what sticks out: the left part of the picture shows.
        var moved = View(new ViewPose(Zoom: 2, PanX: 0.5)).VisibleCrop();
        Near(0, moved.X);
    }

    [Fact]
    public void Screen_places_and_picture_places_agree_when_turned_zoomed_and_moved() {
        var layout = View(new ViewPose(30, 1.3, 0.05, -0.02));
        foreach (var p in new[] { new PointD(10, 20), new PointD(800, 500), new PointD(1500, 900) }) {
            var back = layout.ToScreen(layout.ToPicture(p));
            Near(p.X, back.X);
            Near(p.Y, back.Y);
        }
        var middle = layout.ToPicture(layout.Middle);
        Near(0.5, middle.X);
        Near(0.5, middle.Y);
    }

    [Fact]
    public void A_small_turn_never_steps_over_a_quarter_turn() {
        Assert.Equal((10, false), TurnRules.Step(0, 1, 10));
        Assert.Equal((90, true), TurnRules.Step(80, 1, 15));
        Assert.Equal((100, false), TurnRules.Step(90, 1, 10));
        Assert.Equal((0, true), TurnRules.Step(5, -1, 10));
        Assert.Equal((350, false), TurnRules.Step(0, -1, 10));
        Assert.Equal((0, true), TurnRules.Step(350, 1, 10));
        Assert.Equal(270, TurnRules.QuarterLeft(0));
        Assert.Equal(180, TurnRules.QuarterLeft(270));
        Assert.Equal(0, TurnRules.QuarterLeft(90));
        Assert.Equal(0, TurnRules.QuarterLeft(10));
        Assert.Equal(270, TurnRules.QuarterLeft(350));
        Assert.Equal(90, TurnRules.Quarter(10));
        Assert.Equal(180, TurnRules.Quarter(90));
        Assert.Equal(0, TurnRules.Quarter(270));
        Assert.Equal(-10, TurnRules.Shown(350));
        Assert.Equal(180, TurnRules.Shown(180));
    }
}

/// <summary>The "where to cut" box: drawn, moved and resized on screen, kept in parts of the picture.</summary>
public class AreaModelTests {
    // A 1600×900 picture upright in the middle of a 1600×1000 room (50 pixels of black above and below it).
    static AreaView View(double turn = 0) => new(new PointD(800, 500), new SizeD(1600, 900), turn, new RectD(0, 0, 1600, 1000));
    static AreaModel Drawing() { var model = new AreaModel(); model.SetAvailable(true); model.StartEditing(); return model; }
    static void Near(double want, double got, double within = 0.0005) => Assert.True(Math.Abs(want - got) <= within, $"wanted {want}, got {got}");

    static AreaModel WithBox() {
        var model = Drawing();
        var view = View();
        Assert.True(model.Press(view, new PointD(400, 275)));
        model.Drag(view, new PointD(800, 500));
        model.Release(view);
        return model;
    }

    [Fact]
    public void Dragging_draws_a_box_kept_in_parts_of_the_picture() {
        var area = WithBox().Area!;
        Near(0.25, area.Fraction.X); Near(0.25, area.Fraction.Y); Near(0.25, area.Fraction.Width); Near(0.25, area.Fraction.Height);
        Near(0, area.Turn);
        Near(16 / 9.0, area.Aspect(16 / 9.0));
    }

    [Fact]
    public void Nothing_is_drawn_while_drawing_is_off_or_outside_the_room() {
        var model = new AreaModel();
        Assert.False(model.Press(View(), new PointD(400, 300)));
        model.SetAvailable(true);
        Assert.False(model.Press(View(), new PointD(400, 300)));
        model.StartEditing();
        Assert.False(model.Press(View(), new PointD(-5, 300)));
        Assert.True(model.Press(View(), new PointD(400, 300)));
        model.Cancel();
        Assert.Null(model.Area);
        // A photo: no box can be started at all.
        var photo = new AreaModel();
        photo.StartEditing();
        Assert.False(photo.Editing);
    }

    [Fact]
    public void A_click_or_a_tiny_drag_draws_nothing_and_keeps_the_box_that_was_there() {
        var model = WithBox();
        var view = View();
        var before = model.Area;
        Assert.True(model.Press(view, new PointD(1500, 950)));
        model.Release(view);
        Assert.Equal(before, model.Area);
        Assert.True(model.Press(view, new PointD(1200, 800)));
        model.Drag(view, new PointD(1204, 803));
        model.Release(view);
        Assert.Equal(before, model.Area);
    }

    [Fact]
    public void A_box_reaching_past_the_picture_is_cut_to_the_picture() {
        var model = Drawing();
        var view = View();
        model.Press(view, new PointD(700, 10));
        model.Drag(view, new PointD(900, 300));
        model.Release(view);
        var f = model.Area!.Fraction;
        Near(0, f.Y);
        Near(250 / 900.0, f.Height);
        Near(700 / 1600.0, f.X);
        Near(0.125, f.Width);
        // Wholly beside the picture: nothing is kept.
        Assert.Null(AreaModel.KeepOnPicture(new DrawnArea(new RectD(1.1, 0.2, 0.2, 0.2), 0), 16 / 9.0, 0));
        // A turned box is left as it is.
        var turned = new DrawnArea(new RectD(-0.1, 0.2, 0.4, 0.2), 20);
        Assert.Equal(turned, AreaModel.KeepOnPicture(turned, 16 / 9.0, 0));
    }

    [Fact]
    public void A_corner_a_side_and_the_inside_are_told_apart_and_a_side_is_a_grip_all_along() {
        var size = new SizeD(400, 225);
        Assert.Equal(AreaGrip.Corner, AreaModel.GripAt(new PointD(200, 112.5), size, 11, out int x, out int y));
        Assert.Equal((1, 1), (x, y));
        Assert.Equal(AreaGrip.Corner, AreaModel.GripAt(new PointD(-205, -105), size, 11, out x, out y));
        Assert.Equal((-1, -1), (x, y));
        Assert.Equal(AreaGrip.Edge, AreaModel.GripAt(new PointD(200, 0), size, 11, out x, out y));
        Assert.Equal((1, 0), (x, y));
        // Resizing works anywhere along an edge, not only at its midpoint.
        Assert.Equal(AreaGrip.Edge, AreaModel.GripAt(new PointD(196, 95), size, 11, out x, out y));
        Assert.Equal((1, 0), (x, y));
        Assert.Equal(AreaGrip.Edge, AreaModel.GripAt(new PointD(-120, -118), size, 11, out x, out y));
        Assert.Equal((0, -1), (x, y));
        Assert.Equal(AreaGrip.Move, AreaModel.GripAt(new PointD(0, 0), size, 11, out _, out _));
        Assert.Equal(AreaGrip.Move, AreaModel.GripAt(new PointD(150, -80), size, 11, out _, out _));
        Assert.Equal(AreaGrip.None, AreaModel.GripAt(new PointD(300, 0), size, 11, out _, out _));
        // A small box can still be moved by its middle: the grips never take all of it.
        Assert.Equal(AreaGrip.Move, AreaModel.GripAt(new PointD(0, 0), new SizeD(20, 20), 11, out _, out _));
    }

    [Fact]
    public void The_pointer_says_what_a_press_would_do() {
        var model = WithBox();
        var view = View();
        Assert.Equal(AreaPointer.Move, model.PointerAt(view, new PointD(600, 387)));
        Assert.Equal(AreaPointer.Horizontal, model.PointerAt(view, new PointD(800, 387)));
        Assert.Equal(AreaPointer.Vertical, model.PointerAt(view, new PointD(600, 275)));
        Assert.Equal(AreaPointer.DiagonalDown, model.PointerAt(view, new PointD(800, 500)));
        Assert.Equal(AreaPointer.DiagonalUp, model.PointerAt(view, new PointD(800, 275)));
        Assert.Equal(AreaPointer.Cross, model.PointerAt(view, new PointD(1300, 800)));
        model.StopEditing(view);
        Assert.Equal(AreaPointer.Cross, model.PointerAt(view, new PointD(600, 387)));
    }

    [Fact]
    public void Dragging_a_side_changes_only_that_way_and_the_other_side_stays() {
        var model = WithBox();
        var view = View();
        Assert.True(model.Press(view, new PointD(800, 387.5)));
        model.Drag(view, new PointD(1000, 450));
        model.Release(view);
        var f = model.Area!.Fraction;
        Near(0.25, f.X); Near(0.375, f.Width);
        Near(0.25, f.Y); Near(0.25, f.Height);
    }

    [Fact]
    public void Dragging_the_inside_moves_the_box_without_changing_its_size() {
        var model = WithBox();
        var view = View();
        Assert.True(model.Press(view, new PointD(600, 387.5)));
        model.Drag(view, new PointD(700, 437.5));
        model.Release(view);
        var f = model.Area!.Fraction;
        Near(0.25 + 100 / 1600.0, f.X); Near(0.25 + 50 / 900.0, f.Y);
        Near(0.25, f.Width); Near(0.25, f.Height);
    }

    [Fact]
    public void With_the_shape_kept_a_corner_drag_keeps_it() {
        var model = WithBox();
        var view = View();
        double remembered = 0;
        model.RememberShape = shape => remembered = shape;
        model.SetLocked(true, view);
        Near(16 / 9.0, remembered, 0.001);
        Assert.True(model.Press(view, new PointD(800, 500)));
        model.Drag(view, new PointD(1000, 520));
        model.Release(view);
        Near(16 / 9.0, model.Area!.Aspect(16 / 9.0), 0.001);
        Near(0.25, model.Area.Fraction.X);   // the opposite corner stayed
        Near(0.25, model.Area.Fraction.Y);
    }

    [Fact]
    public void A_first_box_with_the_shape_kept_takes_the_shape_kept_last() {
        var model = Drawing();
        var view = View();
        model.KeptShape = () => 0.75;
        model.SetLocked(true, view);
        model.Press(view, new PointD(400, 100));
        model.Drag(view, new PointD(700, 200));
        model.Release(view);
        Near(0.75, model.Area!.Aspect(16 / 9.0), 0.001);
    }

    [Fact]
    public void A_shape_asked_for_makes_a_box_of_that_shape_in_the_middle_or_reshapes_the_one_there() {
        var model = Drawing();
        var view = View();
        model.SetShape(1, view);
        var made = model.Area!;
        Near(1, made.Aspect(16 / 9.0), 0.001);
        Near(0.5, made.Fraction.X + made.Fraction.Width / 2);
        Near(0.5, made.Fraction.Y + made.Fraction.Height / 2);
        model.SetShape(2, view);
        Near(2, model.Area!.Aspect(16 / 9.0), 0.001);
        Near(made.Fraction.Height, model.Area.Fraction.Height);   // its height stayed, its width followed
        model.SetShape(double.PositiveInfinity, view);
        Near(2, model.Area!.Aspect(16 / 9.0), 0.001);
    }

    [Fact]
    public void Numbers_place_the_box_and_stay_on_the_picture() {
        var model = Drawing();
        var view = View();
        model.Place(10, 20, 30, 40, view);
        Assert.Equal(new RectD(0.1, 0.2, 0.3, 0.4), model.Area!.Fraction);
        model.Place(90, 90, 30, 40, view);
        Near(0.7, model.Area!.Fraction.X); Near(0.6, model.Area.Fraction.Y);
        model.ApplyNumbers(null, null, null, null, 'x', view);
        Near(0.7, model.Area!.Fraction.X);
        model.ApplyNumbers(5, null, null, null, 'x', view);
        Near(0.05, model.Area!.Fraction.X); Near(0.3, model.Area.Fraction.Width);
        // With the shape kept, the side that was not typed follows.
        model.SetLocked(true, view);
        double shape = model.Area!.Aspect(16 / 9.0);
        model.ApplyNumbers(null, null, 20, null, 'w', view);
        Near(shape, model.Area!.Aspect(16 / 9.0), 0.001);
        Near(0.2, model.Area.Fraction.Width);
    }

    [Fact]
    public void The_done_button_goes_under_the_box_or_above_it_or_inside_and_hides_while_dragging() {
        var model = WithBox();
        var room = new RectD(0, 0, 1600, 1000);
        var button = new SizeD(120, 32);
        Assert.Equal(new PointD(540, 512), model.PlaceDone(room, new RectD(400, 275, 400, 225), button));
        Assert.Equal(new PointD(540, 656), model.PlaceDone(room, new RectD(400, 700, 400, 290), button));
        Assert.Equal(new PointD(540, 956), model.PlaceDone(room, new RectD(400, 0, 400, 1000), button));
        // Never past the room's left edge.
        Assert.Equal(4, model.PlaceDone(room, new RectD(0, 275, 60, 225), button)!.Value.X);
        model.Press(View(), new PointD(600, 387));
        Assert.Null(model.PlaceDone(room, new RectD(400, 275, 400, 225), button));
        model.Cancel();
        model.StopEditing(View());
        Assert.Null(model.PlaceDone(room, new RectD(400, 275, 400, 225), button));
    }

    [Fact]
    public void Viewing_the_box_large_puts_its_middle_in_the_middle_of_the_room() {
        var room = new SizeD(1600, 1000);
        var area = new DrawnArea(new RectD(0.25, 0.25, 0.25, 0.25), 0);
        var pose = AreaModel.PoseShowing(area, room, 16 / 9.0);
        Near(4, pose.Zoom);
        var layout = new ViewLayout(room, 16 / 9.0, pose);
        var middle = layout.ToScreen(new PointD(0.375, 0.375));
        Near(800, middle.X, 0.01);
        Near(500, middle.Y, 0.01);
        // A box drawn on a turned picture is shown upright: the picture is turned the way it was then.
        Near(30, AreaModel.PoseShowing(new DrawnArea(new RectD(0.4, 0.4, 0.2, 0.2), 30), room, 16 / 9.0).Rotation);
    }

    [Fact]
    public void A_box_drawn_on_a_turned_picture_is_upright_on_screen_and_turns_with_the_picture_after() {
        var model = Drawing();
        var view = View(30);
        model.Press(view, new PointD(600, 400));
        model.Drag(view, new PointD(900, 600));
        model.Release(view);
        var area = model.Area!;
        Near(30, area.Turn);
        var (middle, size, tilt) = AreaModel.ToScreen(view, area);
        Near(0, tilt);
        Near(750, middle.X, 0.01); Near(500, middle.Y, 0.01);
        Near(300, size.Width, 0.01); Near(200, size.Height, 0.01);
        Near(20, AreaModel.ToScreen(View(50), area).Tilt);
    }

    [Fact]
    public void Bars_are_drawn_on_sides_long_enough() {
        Assert.True(FrameLook.HasBar(300, 1));
        Assert.False(FrameLook.HasBar(24, 1));
    }

    [Fact]
    public void A_drag_another_window_broke_off_puts_the_box_back_and_another_file_ends_drawing() {
        var model = WithBox();
        var before = model.Area;
        model.Press(View(), new PointD(600, 387));
        model.Drag(View(), new PointD(900, 600));
        model.Cancel();
        Assert.Equal(before, model.Area);
        Assert.False(model.Dragging);
        model.SetAvailable(false);
        Assert.False(model.Editing);
        int changed = 0;
        model.Changed += () => changed++;
        model.Clear();
        Assert.Null(model.Area);
        Assert.Equal(1, changed);
        model.Restore(before);
        Assert.Equal(before, model.Area);
    }
}

/// <summary>When the bar and the full-screen title bar show, how times are written, and the marked part.</summary>
public class BarRulesTests {
    static BarInputs Playing() => new(PointerInside: true, PointerY: 300, ViewHeight: 700, BarHeight: 78, FullScreen: false, Playing: true, Paused: false,
        AreaEditing: false, AreaDragging: false, CoverOpen: false, PointerOverBar: false, BarShown: false, BarDragging: false, TitleHeld: false, Scale: 1);

    [Fact]
    public void The_bar_always_shows_in_a_window_and_near_the_bottom_in_full_screen() {
        // In a window it has the strip under the picture to itself and covers nothing, so it is always there.
        Assert.True(BarVisibility.Bar(Playing()));
        Assert.True(BarVisibility.Bar(Playing() with { PointerInside = false }));
        Assert.True(BarVisibility.Bar(Playing() with { AreaEditing = true }));
        var full = Playing() with { FullScreen = true };
        Assert.False(BarVisibility.Bar(full));
        Assert.True(BarVisibility.Bar(full with { PointerY = 650 }));
        Assert.False(BarVisibility.Bar(full with { PointerY = 650, PointerInside = false }));
        // In full screen a pause alone does not bring it up.
        Assert.False(BarVisibility.Bar(full with { Paused = true }));
        // At a larger scale the bar is taller, and the pointer counts as near from further up.
        Assert.False(BarVisibility.Bar(full with { PointerY = 560 }));
        Assert.True(BarVisibility.Bar(full with { PointerY = 560, Scale = 2.25, BarHeight = 176 }));
        // The mouse holding the seek bar keeps it up wherever the pointer went.
        Assert.True(BarVisibility.Bar(full with { PointerInside = false, BarDragging = true }));
    }

    [Fact]
    public void While_a_box_is_drawn_nothing_comes_up_over_the_picture() {
        // (In full screen, where the bar would float over the picture.)
        var drawing = Playing() with { AreaEditing = true, Paused = true, PointerY = 690, FullScreen = true };
        Assert.False(BarVisibility.Bar(drawing));
        Assert.False(BarVisibility.Bar(drawing with { BarShown = true, PointerOverBar = true }));
        Assert.False(BarVisibility.Bar(drawing with { CoverOpen = true }));
        Assert.False(BarVisibility.Bar(drawing with { CoverOpen = true, AreaDragging = true }));
        Assert.False(BarVisibility.Title(drawing with { FullScreen = true, PointerY = 5 }));
    }

    [Fact]
    public void The_title_bar_comes_down_only_in_full_screen_with_the_pointer_at_the_top() {
        Assert.False(BarVisibility.Title(Playing() with { PointerY = 5 }));
        Assert.True(BarVisibility.Title(Playing() with { PointerY = 5, FullScreen = true }));
        Assert.False(BarVisibility.Title(Playing() with { PointerY = 80, FullScreen = true }));
        Assert.True(BarVisibility.Title(Playing() with { PointerY = 80, FullScreen = true, Scale = 2.25 }));
        Assert.True(BarVisibility.Title(Playing() with { PointerY = 300, FullScreen = true, TitleHeld = true }));
    }

    [Fact]
    public void Times_and_sizes_are_written_one_way() {
        Assert.Equal("00:01:02.34", TimeText.Stamp(62340));
        Assert.Equal("00:00:00.00", TimeText.Stamp(-5));
        Assert.Equal("00:00:00.00", TimeText.Stamp(double.NaN));
        Assert.Equal("00:59:59.99", TimeText.Stamp(3599999));
        Assert.Equal("01:00:00.00", TimeText.Stamp(3600000));
        Assert.Equal("2:05", TimeText.Length(125000));
        Assert.Equal("1:02:03", TimeText.Length(3723000));
        Assert.Equal("2KB", TimeText.Size(1536));
        Assert.Equal("1KB", TimeText.Size(10));
        Assert.Equal("5MB", TimeText.Size(5L << 20));
        Assert.Equal("12.5MB", TimeText.Size((long)(12.5 * (1 << 20))));
        Assert.Equal("150MB", TimeText.Size(150L << 20));
        Assert.Equal("1.5GB", TimeText.Size(3L << 29));
    }

    [Fact]
    public void One_key_marks_the_start_then_the_end_then_clears() {
        var part = new PartMarks();
        Assert.Equal(PartMarks.Outcome.Started, part.Cycle(1000, 33));
        Assert.Equal(PartMarks.Outcome.TooClose, part.Cycle(1010, 33));
        Assert.False(part.Whole);
        Assert.Equal(PartMarks.Outcome.Completed, part.Cycle(3000, 33));
        Assert.Equal(new Part(1000, 3000), part.AsPart);
        Assert.Equal(PartMarks.Outcome.Cleared, part.Cycle(5000, 33));
        Assert.False(part.Any);
        // The end may be marked first: the two are put in order.
        part.Cycle(5000, 33);
        Assert.Equal(PartMarks.Outcome.Completed, part.Cycle(2000, 33));
        Assert.Equal(new Part(2000, 5000), part.AsPart);
    }

    [Fact]
    public void Two_right_clicks_mark_a_part_and_a_third_begins_a_new_one() {
        var part = new PartMarks();
        Assert.Equal(PartMarks.Outcome.Started, part.Point(4000, 33));
        Assert.Equal(PartMarks.Outcome.Completed, part.Point(1000, 33));
        Assert.Equal(new Part(1000, 4000), part.AsPart);
        Assert.Equal(PartMarks.Outcome.Started, part.Point(9000, 33));
        Assert.Equal(9000, part.Start);
        Assert.Null(part.End);
    }

    [Fact]
    public void Each_end_can_be_set_by_itself() {
        var part = new PartMarks();
        Assert.Equal(PartMarks.Outcome.EndSet, part.Mark(false, 5000, 33));
        Assert.Equal(PartMarks.Outcome.Completed, part.Mark(true, 2000, 33));
        // A start after the end begins a new part.
        Assert.Equal(PartMarks.Outcome.StartSet, part.Mark(true, 5000, 33));
        Assert.Null(part.End);
        part.Repeat = false;
        part.Clear();
        Assert.True(part.Repeat);
    }

    [Fact]
    public void Clear_voice_is_a_filter_whose_strength_follows_the_number() {
        Assert.Equal("", ClearVoice.Filter(false, 50));
        Assert.Contains("g=3,speechnorm=p=0.9:e=6.25:", ClearVoice.Filter(true, 50));
        Assert.Contains("g=1.5,speechnorm=p=0.9:e=3:", ClearVoice.Filter(true, 25));
        Assert.Contains("e=12.5:", ClearVoice.Filter(true, 100));
        Assert.Equal(ClearVoice.Filter(true, 100), ClearVoice.Filter(true, 900));
        Assert.Equal(ClearVoice.Filter(true, 1), ClearVoice.Filter(true, -4));
    }

    [Fact]
    public void Codecs_are_called_by_the_names_people_know() {
        Assert.Equal("H.264", CodecNames.Of("h264"));
        Assert.Equal("H.265 (HEVC)", CodecNames.Of("HEVC"));
        Assert.Equal("PCM", CodecNames.Of("pcm_s16le"));
        Assert.Equal("PRORES", CodecNames.Of("prores"));
        Assert.Equal("", CodecNames.Of(null));
    }
}

/// <summary>What is drawn inside the video and where it can be clicked: the same numbers.</summary>
public class OsdTests {
    static OsdState Video(double width = 1280, double scale = 1) => new() {
        Size = new SizeD(width, 720), Scale = scale, FileName = "강아지 산책.mp4", Count = "3 / 120", HasPrevious = true, HasNext = true,
        Motion = true, PositionMs = 5000, DurationMs = 20000, HasSound = true, BarVisible = true, AreaAvailable = true,
    };

    [Fact]
    public void Text_is_drawn_as_it_is_whatever_is_in_it() {
        Assert.Equal("", Ass.Escape(null));
        Assert.Equal("a\\\uFEFFb\\{c\\}", Ass.Escape("a\\b{c}"));
        Assert.Equal("x\uFEFF\\Ny", Ass.Escape("x\r\ny"));
        Assert.Equal("\\ha b", Ass.Escape(" a b"));
        // A file named like a drawing command stays a name.
        var state = Video() with { FileName = "{\\an8}\\N제목{\\p1}.mp4" };
        var renderer = new OsdRenderer();
        state = state with { TitleVisible = true };
        string bar = renderer.Draw(state, renderer.Layout(state)).Title;
        Assert.Contains(Ass.Escape(state.FileName), bar);
        Assert.DoesNotContain("{\\an8}\\N제목", bar);
    }

    [Fact]
    public void Everything_in_the_bar_is_inside_the_bar_and_nothing_lies_on_another() {
        var renderer = new OsdRenderer();
        foreach (double scale in new[] { 1.0, 1.5, 2.25, 3.0 })
            foreach (double width in new[] { 2560.0, 1280, 900, 640, 420, 300 }) {
                var state = Video(width, scale);
                var layout = renderer.Layout(state);
                var buttons = layout.Regions.Where(r => r.Hit is not (OsdHit.Bar or OsdHit.Seek)).ToList();
                foreach (var (hit, rect) in buttons) {
                    Assert.True(rect.Left >= -0.5 && rect.Right <= width + 0.5 && rect.Top >= layout.Bar.Top && rect.Bottom <= layout.Bar.Bottom + 0.5, $"{hit} at {rect} is outside the bar ({width} wide, scale {scale})");
                    foreach (var (other, otherRect) in buttons)
                        if (other != hit) Assert.True(rect.Right <= otherRect.Left + 0.5 || otherRect.Right <= rect.Left + 0.5, $"{hit} {rect} lies on {other} {otherRect} ({width} wide, scale {scale})");
                }
                // Close and the controls button are there at every width; what is clicked is what is hit.
                Assert.False(layout.Of(OsdHit.Close).IsEmpty);
                Assert.False(layout.Of(OsdHit.Controls).IsEmpty);
                Assert.Equal(OsdHit.Close, layout.HitAt(layout.Of(OsdHit.Close).Middle));
                Assert.Equal(OsdHit.Seek, layout.HitAt(new PointD(width / 2, layout.TrackY)));
            }
    }

    [Fact]
    public void A_narrow_window_drops_the_name_then_the_volume_line_and_keeps_the_buttons() {
        var renderer = new OsdRenderer();
        var wide = renderer.Layout(Video(1280));
        Assert.True(wide.ShowCaption && wide.ShowVolume && wide.ShowTimeTotal);
        Assert.False(wide.Of(OsdHit.SetCover).IsEmpty);
        var narrow = renderer.Layout(Video(360));
        Assert.False(narrow.ShowCaption);
        Assert.False(narrow.ShowVolume);
        Assert.False(narrow.Of(OsdHit.Play).IsEmpty);
    }

    [Fact]
    public void A_photo_has_the_same_bar_as_a_video_and_what_it_has_no_use_for_does_nothing() {
        var renderer = new OsdRenderer();
        var layout = renderer.Layout(Video() with { Motion = false, HasSound = false, AreaAvailable = true });
        var video = renderer.Layout(Video());
        foreach (var hit in new[] { OsdHit.Play, OsdHit.Seek, OsdHit.Mute, OsdHit.Volume, OsdHit.Previous, OsdHit.Next, OsdHit.Album, OsdHit.CoverWindow, OsdHit.SetCover, OsdHit.Controls, OsdHit.Close, OsdHit.CropEdges }) {
            Assert.False(layout.Of(hit).IsEmpty);
            Assert.Equal(video.Of(hit), layout.Of(hit));
        }
        foreach (var hit in new[] { OsdHit.Play, OsdHit.Seek, OsdHit.Mute, OsdHit.Volume }) Assert.Equal(OsdHit.Bar, layout.HitAt(layout.Of(hit).Middle));
        Assert.Equal(OsdHit.Close, layout.HitAt(layout.Of(OsdHit.Close).Middle));
        Assert.False(layout.Of(OsdHit.Previous).IsEmpty);
        Assert.False(layout.Of(OsdHit.Close).IsEmpty);
    }

    [Fact]
    public void With_a_box_drawn_the_button_says_the_box_and_nothing_moves() {
        var renderer = new OsdRenderer();
        foreach (bool motion in new[] { true, false })
            for (int width = 300; width <= 1600; width += 50) {
                var plain = Video(width) with { Motion = motion };
                var box = plain with { BoxReady = true };
                var a = renderer.Layout(plain);
                var b = renderer.Layout(box);
                Assert.Equal(a.Regions, b.Regions);
                if (a.Of(OsdHit.SetCover).IsEmpty) continue;
                Assert.Contains(Ass.Escape(CoverTexts.SetBoxNow.Now), renderer.Draw(box, b).Bar);
                Assert.DoesNotContain(Ass.Escape(CoverTexts.SetBoxNow.Now), renderer.Draw(plain, a).Bar);
                Assert.Contains(Ass.Escape(CoverTexts.SetNow.Now), renderer.Draw(plain, a).Bar);
            }
        var drawn = new DrawnArea(new RectD(0, 0, 1, 1), 0);
        var button = ControlsList.Rows(SettingsSnapshot.Empty).SelectMany(r => r.Buttons).Single(b => b.Command == "makeCover");
        foreach (bool motion in new[] { true, false }) {
            var ready = ViewerStatus.Empty with { Motion = motion, AreaAvailable = true, Area = drawn };
            Assert.Equal(CoverTexts.SetBoxNow.Now, button.Label(ready));
            Assert.Equal(CoverTexts.SetBoxNowTip, button.TipNow!(ready));
            Assert.Equal(CoverTexts.SetBoxNow.Now, button.Label(ready with { AreaEnlarged = true }));
            foreach (var other in new[] { ready with { AreaEditing = true }, ready with { Area = null }, ready with { AreaAvailable = false } }) {
                Assert.Equal(CoverTexts.SetNow.Now, button.Label(other));
                Assert.Equal(CoverTexts.SetNowTip, button.TipNow!(other));
            }
        }
    }

    [Fact]
    public void A_place_on_the_seek_line_means_a_time_and_a_place_on_the_volume_line_a_volume() {
        var renderer = new OsdRenderer();
        var layout = renderer.Layout(Video());
        Assert.Equal(0, layout.TimeAt(-50, 20000));
        Assert.Equal(20000, layout.TimeAt(5000, 20000));
        Assert.Equal(10000, layout.TimeAt(layout.Track.Left + layout.Track.Width / 2, 20000), 3);
        Assert.Equal(50, layout.VolumeAt(layout.VolumeTrack.Left + layout.VolumeTrack.Width / 2), 3);
        Assert.Equal(100, layout.VolumeAt(99999));
    }

    [Fact]
    public void Hidden_the_bar_draws_nothing_and_takes_no_clicks() {
        var renderer = new OsdRenderer();
        var state = Video() with { BarVisible = false };
        var layout = renderer.Layout(state);
        Assert.Empty(layout.Regions);
        var frame = renderer.Draw(state, layout);
        Assert.Equal("", frame.Bar);
        Assert.Equal("", frame.Title);
        Assert.Equal("", frame.Area);
    }

    [Fact]
    public void In_full_screen_the_title_bar_has_its_three_buttons_at_the_right() {
        var renderer = new OsdRenderer();
        var state = Video() with { BarVisible = false, TitleVisible = true };
        var layout = renderer.Layout(state);
        var close = layout.Of(OsdHit.TitleClose);
        Assert.Equal(1280, close.Right);
        Assert.True(layout.Of(OsdHit.TitleWindowed).Right <= close.Left && layout.Of(OsdHit.TitleMinimize).Right <= layout.Of(OsdHit.TitleWindowed).Left);
        Assert.Equal(OsdHit.TitleBar, layout.HitAt(new PointD(100, 10)));
        Assert.Contains(Ass.Escape(state.FileName), renderer.Draw(state, layout).Title);
    }

    [Fact]
    public void The_note_fades_and_the_file_information_stands_above_it() {
        var renderer = new OsdRenderer();
        var state = Video() with { Note = "소리 80%", NoteOpacity = 1, Info = [("파일", "강아지 산책.mp4")], Status = "여는 중" };
        string corner = renderer.Draw(state, renderer.Layout(state)).Corner;
        Assert.True(corner.IndexOf("파일", StringComparison.Ordinal) < corner.IndexOf("소리 80%", StringComparison.Ordinal));
        Assert.True(corner.IndexOf("소리 80%", StringComparison.Ordinal) < corner.IndexOf("여는 중", StringComparison.Ordinal));
        string gone = renderer.Draw(state with { NoteOpacity = 0 }, renderer.Layout(state)).Corner;
        Assert.DoesNotContain("소리 80%", gone);
    }
}

/// <summary>Subtitle files: read, moved, changed and written back as they were.</summary>
public class SubtitleFileTests {
    static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);
    const string Srt = "1\r\n00:00:01,000 --> 00:00:03,000\r\n첫 줄\r\n\r\n2\r\n00:00:04,500 --> 00:00:06,000\r\n둘째 줄\r\n아래 행\r\n\r\n";

    [Fact]
    public void An_srt_file_is_read_line_by_line_and_written_back_unchanged() {
        var file = SubtitleFile.Parse(@"Q:\a\영화.srt", Utf8(Srt))!;
        Assert.Equal(SubtitleKind.Srt, file.Kind);
        var cues = file.Cues;
        Assert.Equal(2, cues.Count);
        Assert.Equal((1000, 3000, "첫 줄"), (cues[0].StartMs, cues[0].EndMs, cues[0].Text));
        Assert.Equal("둘째 줄\n아래 행", cues[1].Text);
        Assert.False(file.Dirty);
        Assert.Equal(Utf8(Srt), file.Bytes());
    }

    [Fact]
    public void Syncing_a_line_moves_everything_or_only_from_that_line_on_and_can_be_undone() {
        var file = SubtitleFile.Parse(@"Q:\a\영화.srt", Utf8(Srt))!;
        var second = file.Cues[1];
        Assert.True(file.SyncTo(second, 5000, onlyFromHere: false));
        Assert.Equal((1500, 5000), (file.Cues[0].StartMs, file.Cues[1].StartMs));
        Assert.Equal(500, file.MovedMs);
        Assert.True(file.Dirty && file.CanUndo);
        file.Undo();
        Assert.Equal((1000, 4500), (file.Cues[0].StartMs, file.Cues[1].StartMs));
        Assert.True(file.SyncTo(file.Cues[1], 7000, onlyFromHere: true));
        Assert.Equal((1000, 3000, 7000, 8500), (file.Cues[0].StartMs, file.Cues[0].EndMs, file.Cues[1].StartMs, file.Cues[1].EndMs));
        Assert.Contains("00:00:07,000 --> 00:00:08,500", Encoding.UTF8.GetString(file.Bytes()));
        Assert.False(file.SyncTo(file.Cues[1], 7000, onlyFromHere: true));
        file.Revert();
        Assert.False(file.Dirty);
        Assert.Equal(Utf8(Srt), file.Bytes());
    }

    [Fact]
    public void From_a_line_on_moves_the_lines_that_start_there_or_later_and_leaves_an_earlier_line_its_end() {
        // Two lines up at once: the first is still showing when the second starts.
        const string both = "1\n00:00:00,000 --> 00:00:05,000\n먼저 나온 줄\n\n2\n00:00:03,000 --> 00:00:04,000\n겹친 줄\n\n3\n00:00:08,000 --> 00:00:09,000\n뒤 줄\n\n";
        var file = SubtitleFile.Parse(@"Q:\a\겹침.srt", Utf8(both))!;
        var second = file.Cues.OrderBy(c => c.StartMs).ElementAt(1);
        Assert.True(file.SyncTo(second, 4000, onlyFromHere: true));
        var cues = file.Cues.OrderBy(c => c.StartMs).ToList();
        Assert.Equal((0, 5000), (cues[0].StartMs, cues[0].EndMs));
        Assert.Equal((4000, 5000), (cues[1].StartMs, cues[1].EndMs));
        Assert.Equal((9000, 10000), (cues[2].StartMs, cues[2].EndMs));
        file.Undo();
        Assert.False(file.Dirty);
        // In an SMI file a line ends where the next one starts: moved from the second line on, the first ends there too.
        const string smi = "<SAMI><BODY>\r\n<SYNC Start=1000><P Class=KRCC>하나\r\n<SYNC Start=3000><P Class=KRCC>둘\r\n<SYNC Start=5000><P Class=KRCC>&nbsp;\r\n</BODY></SAMI>\r\n";
        var sami = SubtitleFile.Parse(@"Q:\a\영화.smi", Utf8(smi))!;
        Assert.True(sami.Shift(500, 3000));
        Assert.Equal((1000, 3500, 3500, 5500), (sami.Cues[0].StartMs, sami.Cues[0].EndMs, sami.Cues[1].StartMs, sami.Cues[1].EndMs));
    }

    [Fact]
    public void A_file_with_bytes_that_are_no_text_is_never_written_back_with_question_marks() {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        // An old Korean file that breaks off in the middle of a letter (a lone first byte at its very end).
        byte[] bytes = [.. Encoding.GetEncoding(949).GetBytes(Srt), 0x81];
        var file = SubtitleFile.Parse(@"Q:\a\끊긴 자막.srt", bytes)!;
        Assert.Equal("첫 줄", file.Cues[0].Text);
        file.Shift(100);
        // Saving is refused (the explorer says so); the broken byte is not turned into another one.
        Assert.Throws<EncoderFallbackException>(() => file.Bytes());
    }

    [Fact]
    public void A_changed_line_is_written_into_the_file_and_the_rest_stays_byte_for_byte() {
        var file = SubtitleFile.Parse(@"Q:\a\영화.srt", Utf8(Srt))!;
        file.SetText(file.Cues[0], "  고친 줄  \r\n\r\n 둘째 행 ");
        Assert.Equal("고친 줄\n둘째 행", file.Cues[0].Text);
        Assert.True(file.Cues[0].Edited && file.Dirty);
        string written = Encoding.UTF8.GetString(file.Bytes());
        Assert.Equal(Srt.Replace("첫 줄", "고친 줄\r\n둘째 행"), written);
        // Nothing typed, or the same words: nothing changes.
        file.SetText(file.Cues[1], "   ");
        file.SetText(file.Cues[1], "둘째 줄\n아래 행");
        Assert.False(file.Cues[1].Edited);
        file.Undo();
        Assert.False(file.Dirty);
    }

    [Fact]
    public void What_the_player_is_given_carries_the_times_and_lines_as_they_are_now() {
        var file = SubtitleFile.Parse(@"Q:\a\영화.srt", Utf8(Srt))!;
        file.Shift(-250);
        var (text, extension) = file.ForPlayer();
        Assert.Equal(".srt", extension);
        Assert.Contains("00:00:00,750 --> 00:00:02,750\n첫 줄", text);
        Assert.Contains("00:00:04,250 --> 00:00:05,750\n둘째 줄\n아래 행", text);
    }

    [Fact]
    public void An_smi_file_has_its_languages_and_keeps_its_own_way_of_writing_text() {
        const string smi = "<SAMI>\r\n<HEAD>\r\n<STYLE TYPE=\"text/css\">\r\n.KRCC { Name:한국어; lang:ko-KR; }\r\n.ENCC { Name:English; lang:en-US; }\r\n</STYLE>\r\n</HEAD>\r\n<BODY>\r\n" +
            "<SYNC Start=1000><P Class=KRCC>안녕 &amp; 반가워<br>둘째 행\r\n<SYNC Start=1000><P Class=ENCC>Hello\r\n<SYNC Start=3000><P Class=KRCC>&nbsp;\r\n<SYNC Start=3000><P Class=ENCC>&nbsp;\r\n" +
            "<SYNC Start=5000><P Class=KRCC>마지막 줄\r\n</BODY>\r\n</SAMI>\r\n";
        var file = SubtitleFile.Parse(@"Q:\a\영화.smi", Utf8(smi))!;
        Assert.Equal(SubtitleKind.Smi, file.Kind);
        Assert.Equal(["KRCC", "ENCC"], file.Groups);
        Assert.Equal("KRCC", file.ActiveGroup);
        var korean = file.Cues;
        Assert.Equal(2, korean.Count);
        Assert.Equal((1000, 3000, "안녕 & 반가워\n둘째 행"), (korean[0].StartMs, korean[0].EndMs, korean[0].Text));
        // The very last line has no end in the file: it is held a few seconds.
        Assert.Equal(5000 + SubtitleCue.LastLineHold, korean[1].EndMs);
        file.ActiveGroup = "ENCC";
        Assert.Equal("Hello", file.Cues.Single().Text);
        Assert.Equal(Utf8(smi), file.Bytes());
        file.Shift(500);
        Assert.Contains("<SYNC Start=1500>", Encoding.UTF8.GetString(file.Bytes()));
    }

    [Fact]
    public void A_file_in_the_old_Korean_encoding_is_read_and_written_in_it() {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var korean = Encoding.GetEncoding(949);
        byte[] bytes = korean.GetBytes(Srt);
        var file = SubtitleFile.Parse(@"Q:\a\옛 자막.srt", bytes)!;
        Assert.Equal("첫 줄", file.Cues[0].Text);
        Assert.Equal(bytes, file.Bytes());
    }

    [Fact]
    public void Vtt_and_ass_files_are_read_and_an_ass_file_keeps_its_styles() {
        const string vtt = "WEBVTT\n\n00:01.000 --> 00:03.000\n첫 줄\n\n01:00:04.500 --> 01:00:06.000 align:start\n<b>둘째</b> 줄\n\n";
        var web = SubtitleFile.Parse(@"Q:\a\영화.vtt", Utf8(vtt))!;
        Assert.Equal(SubtitleKind.Vtt, web.Kind);
        Assert.Equal((1000, 3000), (web.Cues[0].StartMs, web.Cues[0].EndMs));
        Assert.Equal(3604500, web.Cues[1].StartMs);
        Assert.Equal(".srt", web.ForPlayer().Extension);
        const string ass = "[Script Info]\nScriptType: v4.00+\n\n[V4+ Styles]\nFormat: Name, Fontname, Fontsize\nStyle: Default,Arial,20\n\n[Events]\nFormat: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\n" +
            "Dialogue: 0,0:00:01.00,0:00:03.00,Default,,0,0,0,,{\\an8}첫 줄\\N둘째 행\nDialogue: 0,0:00:04.50,0:00:06.00,Default,,0,0,0,,쉼표, 있는 줄\n";
        var styled = SubtitleFile.Parse(@"Q:\a\영화.ass", Utf8(ass))!;
        Assert.Equal(SubtitleKind.Ass, styled.Kind);
        Assert.Equal(2, styled.Cues.Count);
        Assert.Equal("첫 줄\n둘째 행", styled.Cues[0].Text);
        Assert.Equal("쉼표, 있는 줄", styled.Cues[1].Text);
        var (text, extension) = styled.ForPlayer();
        Assert.Equal(".ass", extension);
        Assert.Contains("Style: Default,Arial,20", text);
        Assert.Equal(Utf8(ass), styled.Bytes());
    }

    [Fact]
    public void What_is_not_a_subtitle_file_is_not_read_as_one() {
        Assert.Null(SubtitleFile.Parse(@"Q:\a\빈 파일.srt", []));
        Assert.Null(SubtitleFile.Parse(@"Q:\a\글.srt", Utf8("그냥 글이에요.\n시간이 없어요.\n")));
        Assert.Equal(SubtitleKind.Smi, SubtitleFile.KindOf(@"Q:\a\영화.SMI"));
        Assert.Equal(SubtitleKind.Ass, SubtitleFile.KindOf(@"Q:\a\영화.ssa"));
    }
}

/// <summary>Where a large view opens: where the last one closed, or beside the ones that are open.</summary>
public class ViewerPlacementTests {
    static readonly RectD Left = new(0, 0, 2560, 1492), Right = new(2560, 0, 1920, 1032);
    static readonly RectD LeftMonitor = new(0, 0, 2560, 1600), RightMonitor = new(2560, 0, 1920, 1080);

    [Fact]
    public void The_first_one_opens_where_the_last_one_closed_if_that_monitor_is_still_there() {
        string? text = ViewerPlacement.Write(new RectD(100, 80, 1200, 700), maximized: true);
        Assert.Equal("100,80,1200,700,1", text);
        var spot = ViewerPlacement.Place([], [Left, Right], [LeftMonitor, RightMonitor], text);
        Assert.Equal(new ViewerPlacement.Spot(new RectD(100, 80, 1200, 700), true, false), spot);
        // It was on the monitor that is gone now: the toolkit places it.
        string? onRight = ViewerPlacement.Write(new RectD(2700, 80, 1200, 700), false);
        Assert.Null(ViewerPlacement.Place([], [Left], [LeftMonitor], onRight).Box);
        Assert.Null(ViewerPlacement.Place([], [Left], [LeftMonitor], null).Box);
        Assert.Null(ViewerPlacement.Place([], [Left], [LeftMonitor], "1,2,three,4").Box);
        // A window too small to be one is not remembered.
        Assert.Null(ViewerPlacement.Write(new RectD(0, 0, 150, 100), false));
        // A monitor that became smaller: the window still fits on it.
        Assert.True(ViewerPlacement.Read("0,0,4000,3000,0", [Left], out var box, out _));
        Assert.Equal(Left, box);
    }

    [Fact]
    public void A_second_one_opens_beside_the_first_without_covering_it() {
        var first = new ViewerPlacement.OpenView(new RectD(100, 100, 1100, 680), false, false, 0);
        var spot = ViewerPlacement.Place([first], [Left, Right], [LeftMonitor, RightMonitor], null);
        Assert.Equal(new RectD(1200, 100, 1100, 680), spot.Box);
        Assert.False(spot.Maximized || spot.FullScreen);
        // No room to the right: to the left, then below.
        var atRight = new ViewerPlacement.OpenView(new RectD(1400, 100, 1100, 680), false, false, 0);
        Assert.Equal(new RectD(300, 100, 1100, 680), ViewerPlacement.Place([atRight], [Left], [LeftMonitor], null).Box);
        var wide = new ViewerPlacement.OpenView(new RectD(200, 50, 2200, 680), false, false, 0);
        Assert.Equal(new RectD(200, 730, 2200, 680), ViewerPlacement.Place([wide], [Left], [LeftMonitor], null).Box);
    }

    [Fact]
    public void Beside_a_maximized_or_full_screen_one_the_next_takes_the_free_monitor_the_same_way() {
        var full = new ViewerPlacement.OpenView(LeftMonitor, false, true, 0);
        var spot = ViewerPlacement.Place([full], [Left, Right], [LeftMonitor, RightMonitor], null);
        Assert.True(spot.FullScreen && !spot.Maximized);
        Assert.True(spot.Box is { } box && box.Left >= Right.Left && box.Right <= Right.Right);
        var maximized = new ViewerPlacement.OpenView(Left, true, false, 0);
        Assert.True(ViewerPlacement.Place([maximized], [Left, Right], [LeftMonitor, RightMonitor], null).Maximized);
        // Every monitor taken: the same way on top, as before.
        var both = ViewerPlacement.Place([full, new ViewerPlacement.OpenView(RightMonitor, false, true, 1)], [Left, Right], [LeftMonitor, RightMonitor], null);
        Assert.True(both.FullScreen);
        Assert.Equal(RightMonitor, both.Box);
    }

    [Fact]
    public void With_no_room_beside_it_goes_to_the_other_monitor_or_a_step_away() {
        var big = new RectD(40, 40, 2400, 1400);
        var other = ViewerPlacement.Beside(big, [big], [Left, Right]);
        Assert.True(other.Left >= Right.Left && other.Right <= Right.Right + 0.5 && other.Bottom <= Right.Bottom + 0.5, other.ToString());
        var step = ViewerPlacement.Beside(big, [big], [Left]);
        Assert.Equal(new RectD(40 + ViewerPlacement.Step, 40 + ViewerPlacement.Step, 2400, 1400), step);
        Assert.Equal(new RectD(40 + 36 * 2.25, 40 + 36 * 2.25, 2400, 1400), ViewerPlacement.Beside(big, [big], [], 2.25));
    }

    [Fact]
    public void Monitors_are_called_by_where_they_are() {
        Assert.StartsWith(L.P("왼쪽 모니터", "Left monitor"), ViewerPlacement.MonitorName(0, 2, true, 2560, 1600));
        Assert.EndsWith("(1920×1080)", ViewerPlacement.MonitorName(1, 2, true, 1920, 1080));
        Assert.StartsWith(L.P("아래쪽 모니터", "Lower monitor"), ViewerPlacement.MonitorName(1, 2, false, 1920, 1080));
        Assert.StartsWith(L.P("모니터", "Monitor"), ViewerPlacement.MonitorName(0, 1, true, 1920, 1080));
    }
}

/// <summary>"Draw big videos the light way": what is done at which shown size.</summary>
public class DrawingTests {
    [Fact]
    public void Only_a_moving_picture_shown_smaller_is_drawn_the_light_way_and_only_when_wanted() {
        foreach (bool turned in new[] { false, true }) {
            Assert.Equal(DrawPlan.Fine, Drawing.For(wanted: false, moving: true, turned, 0.5, DrawPlan.Fine));
            Assert.Equal(DrawPlan.Fine, Drawing.For(wanted: true, moving: false, turned, 0.5, DrawPlan.Fine));
            // Not known yet (the picture's size has not come), at its own size, and enlarged: left alone.
            Assert.Equal(DrawPlan.Fine, Drawing.For(true, true, turned, 0, DrawPlan.Fine));
            Assert.Equal(DrawPlan.Fine, Drawing.For(true, true, turned, 1, DrawPlan.Fine));
            Assert.Equal(DrawPlan.Fine, Drawing.For(true, true, turned, 2.5, DrawPlan.Fine));
        }
        // Upright. A 3840-wide video in a 2560-wide and in a 1920-wide area: the plain scaler does it alone
        // (at half size it reads all four dots of every square).
        Assert.Equal(new DrawPlan(true, 1), Drawing.For(true, true, false, 2560 / 3840.0, DrawPlan.Fine));
        Assert.Equal(new DrawPlan(true, 1), Drawing.For(true, true, false, 0.5, DrawPlan.Fine));
        // In a smaller window it would skip dots: halved first, and quartered where a quarter or less shows.
        Assert.Equal(new DrawPlan(true, 0.5), Drawing.For(true, true, false, 1280 / 3840.0, DrawPlan.Fine));
        Assert.Equal(new DrawPlan(true, 0.25), Drawing.For(true, true, false, 0.2, DrawPlan.Fine));
        Assert.Equal(new DrawPlan(true, 0.25), Drawing.For(true, true, false, 0.1, DrawPlan.Fine));
    }

    [Fact]
    public void A_turned_picture_is_made_as_small_as_it_shows_and_never_smaller() {
        foreach (double scale in new[] { 0.05, 0.2, 0.323, 0.431, 0.5, 0.58, 0.625, 0.7, 0.75, 0.8, 0.875, 0.9, 0.96 }) {
            var plan = Drawing.For(true, true, turned: true, scale, DrawPlan.Fine);
            Assert.True(plan.Plain);
            Assert.True(plan.Part >= Math.Min(scale, 0.5), $"{scale}: {plan.Part}");
            // No more than an eighth (of the stored size) above what is shown, down to the half.
            if (scale >= 0.5) Assert.True(plan.Part - scale < 0.1251, $"{scale}: {plan.Part}");
        }
        Assert.Equal(0.4375, Drawing.For(true, true, true, 0.431, DrawPlan.Fine).Part);
        Assert.Equal(0.625, Drawing.For(true, true, true, 0.58, DrawPlan.Fine).Part);
        Assert.Equal(1, Drawing.For(true, true, true, 0.9, DrawPlan.Fine).Part);
    }

    [Fact]
    public void A_size_right_at_a_line_does_not_flip_back_and_forth() {
        var half = new DrawPlan(true, 0.5);
        var plain = new DrawPlan(true, 1);
        Assert.Equal(plain, Drawing.For(true, true, false, 0.47, plain));
        Assert.Equal(half, Drawing.For(true, true, false, 0.47, half));
        Assert.Equal(plain, Drawing.For(true, true, false, 0.49, half));
        Assert.Equal(DrawPlan.Fine, Drawing.For(true, true, false, 0.99, DrawPlan.Fine));
        Assert.Equal(plain, Drawing.For(true, true, false, 0.99, plain));
        Assert.Equal(DrawPlan.Fine, Drawing.For(true, true, false, 1.03, plain));
        // Turned: the part in use stays a little past its lines, both ways.
        Assert.Equal(half, Drawing.For(true, true, true, 0.52, half));
        Assert.Equal(new DrawPlan(true, 0.625), Drawing.For(true, true, true, 0.54, half));
        Assert.Equal(new DrawPlan(true, 0.625), Drawing.For(true, true, true, 0.48, new DrawPlan(true, 0.625)));
        Assert.Equal(half, Drawing.For(true, true, true, 0.46, new DrawPlan(true, 0.625)));
        // Turned back upright with a part that upright pictures never get: decided afresh.
        Assert.Equal(plain, Drawing.For(true, true, false, 0.58, new DrawPlan(true, 0.625)));
        // Switched off while it was on: fine at once.
        Assert.Equal(DrawPlan.Fine, Drawing.For(false, true, false, 0.3, half));
    }

    [Fact]
    public void The_player_is_told_its_scaler_and_the_shader_its_number() {
        Assert.Contains(("dscale", "bilinear"), Drawing.ScalerOptions(plain: true));
        Assert.Contains(("dscale", "hermite"), Drawing.ScalerOptions(plain: false));
        // Both ways set the same options, so going back leaves nothing of the other way behind.
        Assert.Equal(Drawing.ScalerOptions(true).Select(o => o.Name), Drawing.ScalerOptions(false).Select(o => o.Name));
        Assert.Equal("", Drawing.Options(DrawPlan.Fine));
        Assert.Equal("", Drawing.Options(new DrawPlan(true, 1)));
        Assert.Equal("gj_f=0.5,gj_g=1", Drawing.Options(new DrawPlan(true, 0.5)));
        // Below the half, the second pass makes it smaller again.
        Assert.Equal("gj_f=0.5,gj_g=0.5", Drawing.Options(new DrawPlan(true, 0.25)));
        // The shader works on the stored picture's own parts, before the player has put them together.
        string text = Shaders.Texts[Drawing.SmallerFile];
        Assert.Contains("//!HOOK LUMA", text);
        Assert.Contains("//!HOOK RGB", text);
        Assert.DoesNotContain("//!HOOK MAIN", text);
        Assert.Contains("//!WIDTH HOOKED.w gj_f *", text);
        Assert.True(SettingsSnapshot.Empty.Get(AppSettings.LightDrawing));
        Assert.Contains(AppSettings.LightDrawing, AppSettings.All);
        Assert.Contains(AppSettings.Sections, section => section.Settings.Contains(AppSettings.LightDrawing));
    }
}

/// <summary>Adjustments as shaders for the player, and the same adjustments worked out on a picture.</summary>
public class ShadersAndColorTests {
    [Fact]
    public void Only_the_shaders_that_are_needed_are_loaded_in_their_order() {
        Assert.Empty(Shaders.Files(AdjustValues.None, turned: false));
        Assert.Empty(Shaders.Files(AdjustValues.None, turned: false, late: true));
        Assert.Equal([Shaders.TurnFile], Shaders.Files(AdjustValues.None, turned: true));
        var all = new AdjustValues(Light.Encode(20, LightStyle.Soft), 5, -5, 10, 30);
        Assert.Equal([Shaders.LookFile, Shaders.SharpFile, Shaders.TurnFile], Shaders.Files(all, turned: true));
        // Brightness and the color values are one shader, whichever of them is on.
        Assert.Equal([Shaders.LookFile], Shaders.Files(new AdjustValues(Saturation: 10), false));
        Assert.Equal([Shaders.LookFile], Shaders.Files(new AdjustValues(Light.Encode(-30, LightStyle.Dark)), false));
        // Shown smaller than it is stored: the look goes on after the player has made the picture smaller ...
        Assert.Equal([Shaders.LookLateFile, Shaders.SharpLateFile], Shaders.Files(all, turned: false, late: true));
        // ... but not on a turned picture (the black around it must stay black).
        Assert.Equal([Shaders.LookFile, Shaders.SharpFile, Shaders.TurnFile], Shaders.Files(all, turned: true, late: true));
        foreach (string name in new[] { Shaders.LookFile, Shaders.SharpFile, Shaders.TurnFile }) {
            Assert.Contains("//!HOOK MAIN", Shaders.Texts[name]);
            Assert.DoesNotContain("\r", Shaders.Texts[name].Replace("\r\n", "\n"));
        }
        foreach (var (late, early) in new[] { (Shaders.LookLateFile, Shaders.LookFile), (Shaders.SharpLateFile, Shaders.SharpFile) }) {
            Assert.DoesNotContain("//!HOOK MAIN", Shaders.Texts[late]);
            Assert.Equal(Shaders.Texts[early], Shaders.Texts[late].Replace("//!HOOK PREOUTPUT", "//!HOOK MAIN"));
        }
        // Each part of the look says whether it is on; a part that is off is not worked at all.
        Assert.StartsWith("gj_light=1,gj_tone=0,", Shaders.Options(new AdjustValues(Light.Encode(20, LightStyle.Soft)), PlayerPlacement.Plain));
        Assert.StartsWith("gj_light=0,gj_tone=1,", Shaders.Options(new AdjustValues(Contrast: 10), PlayerPlacement.Plain));
        Assert.DoesNotContain("gj_light", Shaders.Options(new AdjustValues(Sharpness: 30), PlayerPlacement.Plain));
    }

    [Fact]
    public void The_shaders_are_given_their_numbers_with_a_point_whatever_the_language() {
        var before = System.Globalization.CultureInfo.CurrentCulture;
        try {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            var place = new ViewLayout(new SizeD(1600, 1000), 16 / 9.0, new ViewPose(30, 0.5)).ForPlayer();
            string options = Shaders.Options(new AdjustValues(Light.Encode(20, LightStyle.Soft), 10, 0, 0, 40), place);
            Assert.DoesNotContain(";", options);
            foreach (string part in options.Split(',')) {
                string[] pair = part.Split('=');
                Assert.Equal(2, pair.Length);
                Assert.StartsWith("gj_", pair[0]);
                Assert.True(double.TryParse(pair[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _), part);
            }
            Assert.Contains("gj_ct=1.08", options);
            Assert.Contains("gj_sh=0.8", options);
            Assert.Contains("gj_yuvout=1", options);
            Assert.Contains("gj_yuvin=1", options);
            Assert.Contains("gj_cos=0.8660254", options);
            Assert.Contains("gj_sin=0.5", options);
            Assert.Equal("", Shaders.Options(AdjustValues.None, PlayerPlacement.Plain));
        } finally { System.Globalization.CultureInfo.CurrentCulture = before; }
    }

    static byte[] Picture(int width, int height, Func<int, int, (byte B, byte G, byte R)> color) {
        byte[] bgra = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++) {
                var (b, g, r) = color(x, y);
                int i = (y * width + x) * 4;
                bgra[i] = b; bgra[i + 1] = g; bgra[i + 2] = r; bgra[i + 3] = 255;
            }
        return bgra;
    }

    [Fact]
    public void No_adjustment_leaves_a_picture_as_it_is_and_each_one_goes_the_way_it_says() {
        byte[] original = Picture(64, 48, (x, y) => ((byte)(x * 3), (byte)(y * 4), (byte)(x + y)));
        byte[] same = (byte[])original.Clone();
        ColorAdjust.Apply(same, 64, 48, AdjustValues.None);
        Assert.Equal(original, same);

        static double Mean(byte[] p) { double sum = 0; for (int i = 0; i < p.Length; i += 4) sum += p[i] + p[i + 1] + p[i + 2]; return sum / (p.Length / 4 * 3); }
        static double Spread(byte[] p) { double sum = 0; for (int i = 0; i < p.Length; i += 4) sum += Math.Max(p[i], Math.Max(p[i + 1], p[i + 2])) - Math.Min(p[i], Math.Min(p[i + 1], p[i + 2])); return sum / (p.Length / 4); }
        byte[] brighter = (byte[])original.Clone();
        ColorAdjust.Apply(brighter, 64, 48, new AdjustValues(Light.Encode(40, LightStyle.Soft)));
        Assert.True(Mean(brighter) > Mean(original) + 5);
        byte[] darker = (byte[])original.Clone();
        ColorAdjust.Apply(darker, 64, 48, new AdjustValues(Light.Encode(-40, LightStyle.Soft)));
        Assert.True(Mean(darker) < Mean(original) - 5);
        byte[] gray = (byte[])original.Clone();
        ColorAdjust.Apply(gray, 64, 48, new AdjustValues(Saturation: -100));
        Assert.True(Spread(gray) < 2);
        byte[] vivid = (byte[])original.Clone();
        ColorAdjust.Apply(vivid, 64, 48, new AdjustValues(Saturation: 60));
        Assert.True(Spread(vivid) > Spread(original));
        byte[] warm = Picture(32, 32, (_, _) => (128, 128, 128));
        ColorAdjust.Apply(warm, 32, 32, new AdjustValues(Temperature: 60));
        Assert.True(warm[2] > warm[0], $"warmer: red {warm[2]} over blue {warm[0]}");
        // What is see-through stays as see-through as it was.
        byte[] clear = Picture(8, 8, (_, _) => (10, 20, 30));
        for (int i = 3; i < clear.Length; i += 4) clear[i] = 77;
        ColorAdjust.Apply(clear, 8, 8, new AdjustValues(Contrast: 40, Sharpness: 50), hasAlpha: true);
        Assert.All(Enumerable.Range(0, 64), i => Assert.Equal(77, clear[i * 4 + 3]));
    }

    [Fact]
    public void Automatic_adjustment_lifts_a_dark_picture_and_leaves_a_good_one_nearly_alone() {
        byte[] dark = Picture(96, 64, (x, y) => { byte v = (byte)(10 + (x + y) % 40); return (v, v, v); });
        var lifted = ColorAdjust.EstimateAuto(dark, 96, 64);
        Assert.True(Light.Level(lifted.Brightness) > 0, "a dark picture is made brighter: " + lifted);
        byte[] even = Picture(96, 64, (x, y) => { byte v = (byte)(x * 255 / 95); return (v, v, v); });
        var little = ColorAdjust.EstimateAuto(even, 96, 64);
        Assert.True(Math.Abs(Light.Level(little.Brightness)) <= 12 && Math.Abs(little.Contrast) <= 20, "an even picture is nearly left alone: " + little);
        Assert.Equal(little, little.Clamped());
    }

    [Fact]
    public void A_scene_stored_lying_on_its_side_is_stood_up_the_same_way_as_shown_and_as_it_is() {
        // 40x20 as stored, upright it is 20x40. Left half red, right half blue; the top row is marked green.
        const int w = 40, h = 20;
        byte[] data = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++) {
                int i = (y * w + x) * 4;
                bool left = x < w / 2;
                data[i] = (byte)(left ? 0 : 255); data[i + 1] = (byte)(y < 4 ? 255 : 0); data[i + 2] = (byte)(left ? 255 : 0); data[i + 3] = 255;
            }
        var frame = new RawFrame(w, h, w * 4, data, 0);
        static (int B, int G, int R) At(RawFrame f, int x, int y) { int i = y * f.Stride + x * 4; return (f.Data[i], f.Data[i + 1], f.Data[i + 2]); }
        static bool Close((int B, int G, int R) a, (int B, int G, int R) b) => Math.Abs(a.B - b.B) < 60 && Math.Abs(a.G - b.G) < 60 && Math.Abs(a.R - b.R) < 60;
        foreach (int turn in new[] { 90, 270 }) {
            var asItIs = FrameWork.Upright(frame, 0.5, turn);
            var asShown = FrameWork.AsShown(frame, new SizeD(20, 40), 0.5, ViewPose.Plain, AdjustValues.None, 1, turn);
            Assert.Equal((20, 40), (asItIs.Width, asItIs.Height));
            Assert.Equal((20, 40), (asShown.Width, asShown.Height));
            foreach (var (x, y) in new[] { (10, 5), (10, 34), (3, 20), (16, 20) })
                Assert.True(Close(At(asItIs, x, y), At(asShown, x, y)), $"turn {turn}: at {x},{y} as it is {At(asItIs, x, y)}, as shown {At(asShown, x, y)}");
        }
        // The two ways of lying on its side really are different pictures.
        Assert.False(Close(At(FrameWork.Upright(frame, 0.5, 90), 10, 5), At(FrameWork.Upright(frame, 0.5, 270), 10, 5)));
    }

    [Fact]
    public void A_moving_picture_is_given_to_the_player_at_one_even_pace() {
        // Every picture shown the same time: one tick each.
        Same(50, [1, 1, 1], Pace([50, 50, 50]));
        // Different times with a common step: a picture that shows longer is handed over more than once.
        Same(40, [1, 2, 3], Pace([40, 80, 120]));
        // 30 pictures a second, written in whole milliseconds: not 30 ms each (that played a tenth too fast).
        Same(100 / 3.0, [1, 1, 1], Pace([33, 33, 34]));
        Same(50 / 3.0, [1, 1, 1], Pace([17, 16, 17]));
        // The same with a picture that stays (equal ones are put together, and a pause at the end).
        Same(100 / 3.0, [1, 2, 1, 15, 2], Pace([33, 67, 34, 500, 66]));
        // No common step to speak of: counted in hundredths of a second.
        Same(10, [7, 3, 12], Pace([70, 30, 115]));
        // A very long hold next to very short ones: the pace gets coarser rather than the count of ticks endless.
        var (coarse, counts) = Pace([10, 60000], 100);
        Assert.True(counts.Sum() <= 100 && counts[0] == 1 && coarse > 10, $"{coarse} ms: {string.Join(",", counts)}");
        Same(100, [], Pace([]));
        // A time of 10 ms or less means a tenth of a second, as in browsers.
        Assert.Equal(100, MovingPicture.ShownFor(0));
        Assert.Equal(100, MovingPicture.ShownFor(10));
        Assert.Equal(11, MovingPicture.ShownFor(11));

        static (double, int[]) Pace(int[] times, int most = 30000) => MovingPicture.Pace(times, most);
        static void Same(double tick, int[] each, (double Tick, int[] Each) got) { Assert.Equal(tick, got.Tick, 6); Assert.Equal(each, got.Each); }
    }

    [Fact]
    public void Only_a_WebP_that_says_it_moves_is_taken_for_a_moving_one() {
        byte[] head = new byte[30];
        "RIFF"u8.CopyTo(head);
        "WEBPVP8X"u8.CopyTo(head.AsSpan(8));
        Assert.False(MovingPicture.LooksMoving(head));
        head[20] = 0x02;
        Assert.True(MovingPicture.LooksMoving(head));
        Assert.False(MovingPicture.LooksMoving(head.AsSpan(0, 20)));
        head[20] = 0x10;   // has transparency, does not move
        Assert.False(MovingPicture.LooksMoving(head));
        "VP8 "u8.CopyTo(head.AsSpan(12));
        head[20] = 0x02;
        Assert.False(MovingPicture.LooksMoving(head));
        Assert.False(MovingPicture.LooksMoving("GIF89a and then some more bytes"u8));
        Assert.Null(MovingPicture.Open(head));
    }

    [Fact]
    public void The_silent_sound_file_is_a_wav_file_of_nothing() {
        byte[] wav = SilentSound.Wav(0.2);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal("WAVEfmt ", Encoding.ASCII.GetString(wav, 8, 8));
        Assert.Equal(wav.Length - 8, BitConverter.ToInt32(wav, 4));
        Assert.Equal(48000, BitConverter.ToInt32(wav, 24));
        Assert.Equal(2, BitConverter.ToInt16(wav, 22));
        Assert.Equal(9600 * 4, BitConverter.ToInt32(wav, 40));
        Assert.All(wav.Skip(44), b => Assert.Equal(0, b));
    }
}

/// <summary>The controls window's list: everything a key does can also be done with the mouse alone.</summary>
public class ControlsListTests {
    [Fact]
    public void Menu_hides_skips_and_movement_until_selected() {
        var initial = ControlsList.Rows(SettingsSnapshot.Empty).SelectMany(row => row.Buttons);
        Assert.Null(SettingsSnapshot.Empty.ViewerKeys().CommandFor(KeyCode.V, KeyMods.Ctrl));
        Assert.Single(initial, b => b.Command == "slides");
        Assert.Single(initial, b => b.Command == "mirror");
        Assert.DoesNotContain(initial, b => b.Command is "aiWork" or "aiLagDiagnose");
        Assert.Single(initial, b => b.Command == "thumbnailBox");
        Assert.DoesNotContain(initial, b => b.Command is "back" or "panLeft" or "saveGif" or "contrastDown");
        var requested = ControlsList.Rows(SettingsSnapshot.Empty.WithStored("menuRows", "move,skip")).SelectMany(row => row.Buttons);
        Assert.Contains(requested, b => b.Command == "back");
        Assert.Contains(requested, b => b.Command == "panLeft");
        Assert.Equal("openAudioSync", Assert.Single(requested, b => b.Command == "openAudioSync").Command);
    }

    [Fact]
    public void Menu_quick_actions_and_selection() {
        var rows = ControlsList.Rows(SettingsSnapshot.Empty);
        Assert.Equal(["play", "coverWindow", "movingWindow", "saveJpg", "recycle"], rows[0].Buttons.Select(b => b.Command));
        // Folded: [구간 분석], [선명한 장면], AI editing and [TV에 띄우기] are in the [더 보기] row near the end.
        Assert.DoesNotContain(rows.Single(r => r.Name == ViewerTexts.RowPart).Buttons, b => b.Command == "findGaps");
        Assert.Equal(["findGaps", "sharpFrame", "photoUpscale", "photoErase", "mirror"], rows.Single(r => r.Section == "more").Buttons.Select(b => b.Command));
        foreach (string command in new[] { "recycle", "saveJpg", "movingWindow", "coverWindow" })
            Assert.Single(rows.SelectMany(r => r.Buttons), b => b.Command == command);
        var partOnly = ControlsList.Rows(SettingsSnapshot.Empty.WithStored("menuRows", "create"));
        Assert.Single(partOnly.SelectMany(r => r.Buttons), b => b.Command == "movingWindow");
    }

    [Fact]
    public void The_right_click_menu_holds_every_button_in_one_column_with_seven_submenus() {
        foreach (var settings in new[] { SettingsSnapshot.Empty, SettingsSnapshot.Empty.WithStored("menuRows", "move,skip"), SettingsSnapshot.Empty.WithStored("menuRows", "create,part") }) {
            var menu = ControlsList.Menu(settings);
            var rows = ControlsList.Rows(settings).SelectMany(r => r.Buttons).Select(b => b.Command).ToHashSet();
            var lines = ControlsList.MenuCommands(menu).ToList();
            Assert.Empty(rows.Except(lines));
            Assert.Empty(lines.Except(rows));
            Assert.Equal(lines.Count, lines.Distinct().Count());
        }
        var plain = ControlsList.Menu(SettingsSnapshot.Empty);
        var top = plain.Where(n => n.Kind != MenuNodeKind.Divider).ToList();
        Assert.Equal("play", top[0].Button!.Command);
        Assert.Equal(["coverWindow", "movingWindow", "saveJpg", "sourceScene"], top.Skip(1).Take(4).Select(n => n.Button!.Command));
        Assert.Equal([ControlsList.MenuPlay, ControlsList.MenuSubtitles, ControlsList.MenuSound, ControlsList.MenuPicture, ControlsList.MenuCreate, ControlsList.MenuFile, ControlsList.MoreRow],
            top.Where(n => n.Kind == MenuNodeKind.Sub).Select(n => n.Name!));
        Assert.Equal(["recycle", "close"], top.TakeLast(2).Select(n => n.Button!.Command));
        // No divider at either end of a list, or two in a row.
        void Tidy(IReadOnlyList<MenuNode> nodes) {
            Assert.NotEqual(MenuNodeKind.Divider, nodes[0].Kind);
            Assert.NotEqual(MenuNodeKind.Divider, nodes[^1].Kind);
            for (int i = 1; i < nodes.Count; i++) Assert.False(nodes[i].Kind == MenuNodeKind.Divider && nodes[i - 1].Kind == MenuNodeKind.Divider);
            foreach (var sub in nodes.Where(n => n.Kind == MenuNodeKind.Sub)) Tidy(sub.Under);
        }
        Tidy(plain);
        // [비율·숫자] is inside [가장자리 자르기 ›], and [더 보기 ›] holds the folded buttons and the help.
        MenuNode Sub(IEnumerable<MenuNode> nodes, LocalText name) => nodes.First(n => n.Kind == MenuNodeKind.Sub && n.Name == name);
        Assert.Contains("areaPanel", ControlsList.MenuCommands(Sub(Sub(plain, ControlsList.MenuCreate).Under, ViewerTexts.RowArea).Under));
        Assert.Equal(["findGaps", "sharpFrame", "photoUpscale", "photoErase", "mirror", "lagFix", "reportProblem"], ControlsList.MenuCommands(Sub(plain, ControlsList.MoreRow).Under));
    }

    [Fact]
    public void Each_number_of_the_menu_can_be_typed_in_its_submenu() {
        var plain = ControlsList.Menu(SettingsSnapshot.Empty);
        IEnumerable<MenuNode> All(IEnumerable<MenuNode> nodes) => nodes.SelectMany(n => All(n.Under).Prepend(n));
        var numbers = All(plain).Where(n => n.Kind == MenuNodeKind.Number).Select(n => n.Number!.Id).ToList();
        Assert.Equal(["speed", "subSize", "subDelay", "volume", "voice", "audio", "brightness", "turn", "zoom"], numbers);
        var status = ViewerStatus.Empty with { Speed = 1.25, Volume = 80, AudioDelay = -0.2, Turn = 350, Zoom = 2 };
        Assert.Equal("1.25×", ControlsList.Numbers["speed"].Text(status));
        Assert.Equal("80%", ControlsList.Numbers["volume"].Text(status));
        Assert.Equal("-10°", ControlsList.Numbers["turn"].Text(status));
        // Lines that are on or off say it with ✓, not in their words.
        var on = ViewerStatus.Empty with { Motion = true, HasSound = true, SubtitlesVisible = true, OnTop = true };
        var checks = All(plain).Where(n => n.Checked != null).ToDictionary(n => n.Button!.Command, n => n.Checked!(on));
        Assert.True(checks["mute"] && checks["subtitlesShow"] && checks["onTop"]);
        Assert.False(checks["fullScreen"]);
    }

    [Fact]
    public void Black_borders_detect_all_four_edges_and_leave_dark_frames_alone() {
        var frame = new RawFrame(12, 10, 48, new byte[480], 0);
        Assert.True(ViewerEngine.BlackBorders(frame).IsEmpty);
        for (int y = 1; y < 8; y++)
            for (int x = 3; x < 11; x++) frame.Data[y * 48 + 4 * x] = 255;
        Assert.Equal(new RectD(3d/12, 1d/10, 8d/12, 7d/10), ViewerEngine.BlackBorders(frame));
    }

    [Fact]
    public void Every_button_does_something_that_exists_and_says_what_it_is() {
        var statuses = new[] { ViewerStatus.Empty, ViewerStatus.Empty with { Motion = true, HasSound = true, Paused = true, PartStartMs = 1, PartEndMs = 2, AreaEditing = true, Area = new DrawnArea(new RectD(0, 0, 1, 1), 0) } };
        foreach (var row in ControlsList.Rows(SettingsSnapshot.Empty))
            foreach (var button in row.Buttons) {
                Assert.True(Commands.Find(button.Command) != null || ControlsList.Own.Contains(button.Command), button.Command + " is neither a command nor one of the window's own");
                foreach (var status in statuses) Assert.False(string.IsNullOrWhiteSpace(button.Label(status)), button.Command + " says nothing");
                // A button for a command shows that command's first key, unless the button says its own.
                if (Commands.Find(button.Command) is { } command && button.Key == null) Assert.Equal(KeyNames.Label(command.Default), ControlsList.KeyOf(button, KeyMap.Defaults));
            }
    }

    [Fact]
    public void A_photo_hides_motion_rows() {
        var rows = ControlsList.Rows(SettingsSnapshot.Empty);
        var video = ViewerStatus.Empty with { Motion = true, HasSound = true };
        var photo = ViewerStatus.Empty;
        HashSet<string> Shown(ViewerStatus status) => rows.Where(r => r.Shown?.Invoke(status) ?? true).SelectMany(r => r.Buttons).Select(b => b.Command).ToHashSet();
        HashSet<string> On(ViewerStatus status) => rows.Where(r => r.Shown?.Invoke(status) ?? true).SelectMany(r => r.Buttons).Where(b => b.Enabled?.Invoke(status) ?? true).Select(b => b.Command).ToHashSet();
        Assert.Contains("mute", Shown(video));
        Assert.DoesNotContain("partStart", Shown(photo));
        Assert.Contains("play", On(video));
        foreach (string id in new[] { "play", "sceneForward", "mute", "faster", "partStart" }) Assert.DoesNotContain(id, On(photo));
        foreach (string id in new[] { "saveJpg", "makeCover", "coverWindow", "turnRight", "brighter" }) Assert.Contains(id, On(photo));
        // A silent video's sound buttons are pale too.
        Assert.DoesNotContain("mute", On(video with { HasSound = false }));
        Assert.Contains("mute", On(video));
    }

    [Fact]
    public void The_skip_buttons_say_the_seconds_set_in_the_options() {
        var rows = ControlsList.Rows(SettingsSnapshot.Empty.WithStored("menuRows", "skip").With(AppSettings.SkipSeconds, 12));
        var labels = rows.SelectMany(r => r.Buttons).Where(b => b.Command is "back" or "forward").Select(b => b.Label(ViewerStatus.Empty)).ToList();
        Assert.Equal(2, labels.Count);
        Assert.All(labels, label => Assert.Contains("12", label));
    }

    [Fact]
    public void Every_skip_has_its_own_time_and_a_key_that_was_changed_is_the_one_shown() {
        var empty = SettingsSnapshot.Empty;
        Assert.Equal([5, 30, 60, 300, 0.5, 1], AppSettings.SkipTimes.Take(6).Select(t => empty.Get(t)));
        Assert.Equal(6, empty.Get(AppSettings.SkipCount));
        Assert.Equal(0.1, empty.With(AppSettings.SkipTimes[4], 0).Get(AppSettings.SkipTimes[4]));
        Assert.Equal(10, empty.WithStored("skipSeconds", "10").Get(AppSettings.SkipSeconds));   // what was saved before
        Assert.Equal(0.25, empty.With(AppSettings.SkipTimes[4], 0.25).Get(AppSettings.SkipTimes[4]));
        Assert.Equal((3, -1), SkipSlots.Of("back300"));
        Assert.Null(SkipSlots.Of("play"));
        Assert.All(SkipSlots.Ids, pair => { Assert.NotNull(Commands.Find(pair.Back)); Assert.NotNull(Commands.Find(pair.Forward)); });
        Assert.False(SkipSlots.Exists(Commands.Find("skip7back")!, empty));
        Assert.DoesNotContain(ControlsList.Rows(empty).SelectMany(r => r.Buttons), b => b.Command == "skip7back");
        var changed = KeyMap.Defaults.With(Commands.Find("play")!, new KeyChord(KeyCode.F12));
        Assert.Equal("F12", ControlsList.KeyOf(ControlsList.Rows(empty).SelectMany(r => r.Buttons).First(b => b.Command == "play"), changed));
    }
}

public class ViewerSettingsTests {
    [Fact]
    public void The_large_views_settings_are_in_the_options_with_their_defaults() {
        var empty = SettingsSnapshot.Empty;
        Assert.Equal(5, empty.Get(AppSettings.SkipSeconds));
        Assert.Equal(200, empty.Get(AppSettings.SceneStep));
        Assert.Equal(3, empty.Get(AppSettings.BrightnessStep));
        Assert.Equal(100, empty.Get(AppSettings.SubtitleScale));
        Assert.True(empty.Get(AppSettings.SaveAsShown));
        foreach (var setting in new SettingDef[] { AppSettings.SkipSeconds, AppSettings.SceneStep, AppSettings.BrightnessStep, AppSettings.SubtitleScale, AppSettings.SaveAsShown, AppSettings.NewFilePlace }) {
            Assert.Contains(setting, AppSettings.All);
            Assert.Contains(AppSettings.Sections, section => section.Settings.Contains(setting));
        }
    }

    [Fact]
    public void The_large_views_words_are_there_in_both_languages() {
        _ = ViewerTexts.Close;
        var texts = LocalText.All;
        Assert.Contains(ViewerTexts.Close, texts);
        Assert.Contains(ViewerTexts.AreaDone, texts);
        Assert.False(string.IsNullOrWhiteSpace(ViewerTexts.AreaDone.En));
    }
}
