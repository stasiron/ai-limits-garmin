import Toybox.Application;
import Toybox.Graphics;
import Toybox.Lang;
import Toybox.Math;
import Toybox.System;
import Toybox.Time;
import Toybox.Time.Gregorian;
import Toybox.WatchUi;

// Analog face: Claude usage on the left arc (orange), Antigravity on the right arc (blue),
// both growing from 0 % at the bottom to 100 % at the top.
// Battery: redraw once a minute asleep (no partial updates, no seconds hand); seconds only while
// awake after a wrist gesture. AMOLED always-on mode draws < 10 % of pixels (outline hands, thin arcs).
class FaceView extends WatchUi.WatchFace {
    // Palette.
    const C_ORANGE = 0xFF5A1F;
    const C_ORANGE_TRACK = 0x3A1C10;
    const C_BLUE = 0x2D6BF0;
    const C_BLUE_TRACK = 0x0E1A38;
    const C_SCALE = 0x6E6E6E;
    const C_HAND = 0x2E3237;
    const C_HAND_EDGE = 0x9AA1A9;
    const C_SECOND = 0x70757B;

    // Arc geometry: degrees as Dc.drawArc uses them (0 = 3 o'clock, counter-clockwise).
    const SPAN = 125;

    private var _cx as Number = 0;
    private var _cy as Number = 0;
    private var _r as Number = 0;
    private var _pen as Number = 4;
    private var _awake as Boolean = false;
    private var _fScale as Graphics.VectorFont or Null = null;
    private var _fMark as Graphics.VectorFont or Null = null;
    private var _fDate as Graphics.VectorFont or Null = null;

    private var _data as Array<Number> or Null = null;
    private var _window as Number = 0;
    private var _loadedMin as Number = -1;

    function initialize() {
        WatchFace.initialize();
    }

    function onLayout(dc as Graphics.Dc) as Void {
        _cx = dc.getWidth() / 2;
        _cy = dc.getHeight() / 2;
        _r = _cx < _cy ? _cx : _cy;
        _pen = (_r * 0.026).toNumber();
        if (_pen < 3) {
            _pen = 3;
        }
        if (Graphics has :getVectorFont) {
            _fScale = Graphics.getVectorFont({ :face => ["RobotoCondensedRegular", "RobotoRegular"], :size => (_r * 0.085).toNumber() });
            _fDate = Graphics.getVectorFont({ :face => ["RobotoRegular", "RobotoCondensedRegular"], :size => (_r * 0.125).toNumber() });
            _fMark = Graphics.getVectorFont({ :face => ["RobotoCondensedBold", "RobotoCondensedRegular", "RobotoRegular"], :size => (_r * 0.092).toNumber() });
        }
    }

    function onExitSleep() as Void {
        _awake = true;
        WatchUi.requestUpdate();
    }

    function onEnterSleep() as Void {
        _awake = false;
        WatchUi.requestUpdate();
    }

    function onUpdate(dc as Graphics.Dc) as Void {
        var clock = System.getClockTime();
        // Storage is read at most once a minute or when new data arrived.
        if (gDirty || clock.min != _loadedMin) {
            _data = Store.data();
            var w = Application.Properties.getValue("window");
            _window = (w instanceof Number && w == 1) ? 1 : 0;
            _loadedMin = clock.min;
            gDirty = false;
        }

        dc.setColor(Graphics.COLOR_BLACK, Graphics.COLOR_BLACK);
        dc.clear();
        if (dc has :setAntiAlias) {
            dc.setAntiAlias(true);
        }

        var ds = System.getDeviceSettings();
        var aod = !_awake && (ds has :requiresBurnInProtection) && ds.requiresBurnInProtection;
        var pc = Store.pct(_data, _window);
        var pa = Store.pct(_data, 2 + _window);

        if (aod) {
            drawAod(dc, clock, pc, pa);
            return;
        }
        drawSide(dc, 0, pc, C_ORANGE, C_ORANGE_TRACK);
        drawSide(dc, 1, pa, C_BLUE, C_BLUE_TRACK);
        drawClaudeLogo(dc, _cx - (_r * 0.39).toNumber(), _cy - (_r * 0.40).toNumber(), (_r * 0.115).toNumber());
        drawAgLogo(dc, _cx + (_r * 0.39).toNumber(), _cy - (_r * 0.41).toNumber(), (_r * 0.11).toNumber());
        drawTicksAndDate(dc);
        drawHands(dc, clock, _awake);
    }

    // ---------------- geometry helpers ----------------

    // side 0 = left (0 % at 240 deg, rising clockwise to 115 deg), side 1 = right (300 -> 65 deg).
    private function ang(side as Number, f as Float) as Float {
        var a = side == 0 ? 240.0 - SPAN * f : -60.0 + SPAN * f;
        return a < 0 ? a + 360.0 : a;
    }

    private function px(deg as Float, rad as Float) as Number {
        return (_cx + rad * Math.cos(Math.toRadians(deg))).toNumber();
    }

    private function py(deg as Float, rad as Float) as Number {
        return (_cy - rad * Math.sin(Math.toRadians(deg))).toNumber();
    }

    // Arc from fraction f0 to f1 with round caps.
    private function arc(dc as Graphics.Dc, side as Number, f0 as Float, f1 as Float, rad as Number, pen as Number) as Void {
        if (f1 <= f0) {
            return;
        }
        var a0 = ang(side, f0);
        var a1 = ang(side, f1);
        dc.setPenWidth(pen);
        dc.drawArc(_cx, _cy, rad, side == 0 ? Graphics.ARC_CLOCKWISE : Graphics.ARC_COUNTER_CLOCKWISE, a0, a1);
        var cap = pen / 2;
        dc.fillCircle(px(a0, rad.toFloat()), py(a0, rad.toFloat()), cap);
        dc.fillCircle(px(a1, rad.toFloat()), py(a1, rad.toFloat()), cap);
    }

    // ---------------- dial ----------------

    private function drawSide(dc as Graphics.Dc, side as Number, p as Number, fill as Number, track as Number) as Void {
        var rArc = (_r * 0.905).toNumber();
        var f = p < 0 ? 0.0 : p / 100.0;

        dc.setColor(track, Graphics.COLOR_TRANSPARENT);
        arc(dc, side, f, 1.0, rArc, _pen);
        if (p > 0) {
            dc.setColor(fill, Graphics.COLOR_TRANSPARENT);
            arc(dc, side, 0.0, f, rArc, _pen);
        }

        // Scale: 0..100 % labels with three dots between them.
        var rLab = _r * 0.79;
        dc.setColor(C_SCALE, Graphics.COLOR_TRANSPARENT);
        for (var i = 0; i <= 4; i++) {
            // Without vector fonts the plain text is large: keep 25/50/75 only (no clash with date / bottom).
            if (_fScale != null || (i > 0 && i < 4)) {
                label(dc, side, i * 0.25, (i * 25).toString() + "%", _fScale != null ? rLab : _r * 0.74, _fScale, Graphics.FONT_XTINY);
            }
            if (i < 4) {
                for (var j = 1; j <= 3; j++) {
                    var a = ang(side, i * 0.25 + j * 0.0625);
                    dc.fillCircle(px(a, rLab), py(a, rLab), _r / 110 + 1);
                }
            }
        }

        // Marker: short tick inward from the bar + current value.
        if (p >= 0) {
            var a = ang(side, f);
            dc.setColor(0x8A8A8A, Graphics.COLOR_TRANSPARENT);
            dc.setPenWidth(_pen / 2 + 1);
            dc.drawLine(px(a, _r * 0.875), py(a, _r * 0.875), px(a, _r * 0.835), py(a, _r * 0.835));
            dc.setColor(Graphics.COLOR_WHITE, Graphics.COLOR_TRANSPARENT);
            label(dc, side, f, p.toString() + "%", _r * 0.685, _fMark, Graphics.FONT_XTINY);
        }
    }

    // Text along the arc where vector fonts exist, plain text elsewhere.
    private function label(dc as Graphics.Dc, side as Number, f as Float, t as String, rad as Float,
                           vf as Graphics.VectorFont or Null, bf as Graphics.FontType) as Void {
        var a = ang(side, f);
        if (vf != null && (dc has :drawRadialText)) {
            dc.drawRadialText(_cx, _cy, vf, t, Graphics.TEXT_JUSTIFY_CENTER | Graphics.TEXT_JUSTIFY_VCENTER, a, rad,
                Graphics.RADIAL_TEXT_DIRECTION_COUNTER_CLOCKWISE);
        } else {
            dc.drawText(px(a, rad), py(a, rad), bf, t, Graphics.TEXT_JUSTIFY_CENTER | Graphics.TEXT_JUSTIFY_VCENTER);
        }
    }

    private function drawTicksAndDate(dc as Graphics.Dc) as Void {
        dc.setColor(0x7A7A7A, Graphics.COLOR_TRANSPARENT);
        dc.setPenWidth(_pen / 2 + 1);
        var t0 = (_r * 0.035).toNumber();
        var t1 = (_r * 0.10).toNumber();
        dc.drawLine(_cx, _cy - _r + t0, _cx, _cy - _r + t1);
        dc.drawLine(_cx, _cy + _r - t0, _cx, _cy + _r - t1);

        var info = Gregorian.info(Time.now(), Time.FORMAT_MEDIUM);
        var txt = (info.day_of_week as String).toUpper() + " " + info.day.toString();
        dc.setColor(Graphics.COLOR_WHITE, Graphics.COLOR_TRANSPARENT);
        var font = _fDate != null ? _fDate : Graphics.FONT_TINY;
        dc.drawText(_cx, _cy - (_r * 0.69).toNumber(), font, txt, Graphics.TEXT_JUSTIFY_CENTER | Graphics.TEXT_JUSTIFY_VCENTER);
    }

    // Orange twelve-ray starburst (drawn, no bitmap).
    private function drawClaudeLogo(dc as Graphics.Dc, x as Number, y as Number, s as Number) as Void {
        dc.setColor(C_ORANGE, Graphics.COLOR_TRANSPARENT);
        var w = s / 6;
        dc.setPenWidth(w < 2 ? 2 : w);
        for (var i = 0; i < 12; i++) {
            var a = Math.toRadians(i * 30 + 8);
            var len = (i % 2 == 0) ? s : s * 0.82;
            var r0 = s * 0.18;
            dc.drawLine((x + r0 * Math.cos(a)).toNumber(), (y - r0 * Math.sin(a)).toNumber(),
                        (x + len * Math.cos(a)).toNumber(), (y - len * Math.sin(a)).toNumber());
        }
    }

    // Blue triangle with a notch in its base, two tones to suggest the gradient.
    private function drawAgLogo(dc as Graphics.Dc, x as Number, y as Number, s as Number) as Void {
        var top = [x, y - s];
        var bl = [x - s * 1.1, y + s * 0.8];
        var br = [x + s * 1.1, y + s * 0.8];
        var nl = [x - s * 0.42, y + s * 0.8];
        var nt = [x, y + s * 0.18];
        var nr = [x + s * 0.42, y + s * 0.8];
        dc.setColor(0x1F4FC8, Graphics.COLOR_TRANSPARENT);
        dc.fillPolygon([top, br, nr, nt, nl, bl] as Array<Graphics.Point2D>);
        dc.setColor(0x5AA2FF, Graphics.COLOR_TRANSPARENT);
        dc.fillPolygon([top, nt, nl, bl] as Array<Graphics.Point2D>);
    }

    // ---------------- hands ----------------

    // Point at distance d along the hand (angle a, radians clockwise from 12) and o sideways.
    private function hp(a as Float, d as Float, o as Float) as Graphics.Point2D {
        return [(_cx + d * Math.sin(a) + o * Math.cos(a)).toNumber(), (_cy - d * Math.cos(a) + o * Math.sin(a)).toNumber()];
    }

    private function hand(dc as Graphics.Dc, a as Float, len as Float, tail as Float, wb as Float, wt as Float, outlineOnly as Boolean) as Void {
        var pts = [hp(a, -tail, -wb), hp(a, len - wt * 2, -wt), hp(a, len, 0.0), hp(a, len - wt * 2, wt), hp(a, -tail, wb)] as Array<Graphics.Point2D>;
        if (!outlineOnly) {
            dc.setColor(C_HAND, Graphics.COLOR_TRANSPARENT);
            dc.fillPolygon(pts);
        }
        dc.setColor(outlineOnly ? 0x5A5A5A : C_HAND_EDGE, Graphics.COLOR_TRANSPARENT);
        dc.setPenWidth(outlineOnly ? 2 : 1);
        for (var i = 0; i < pts.size(); i++) {
            var p = pts[i];
            var q = pts[(i + 1) % pts.size()];
            dc.drawLine(p[0], p[1], q[0], q[1]);
        }
    }

    private function drawHands(dc as Graphics.Dc, c as System.ClockTime, seconds as Boolean) as Void {
        var r = _r.toFloat();
        var twoPi = Math.PI * 2;
        var ha = ((c.hour % 12) * 60 + c.min) / 720.0 * twoPi;
        var ma = (c.min + (seconds ? c.sec / 60.0 : 0.0)) / 60.0 * twoPi;
        hand(dc, ha, r * 0.52, r * 0.08, r * 0.032, r * 0.018, false);
        hand(dc, ma, r * 0.86, r * 0.08, r * 0.026, r * 0.014, false);
        if (seconds) {
            var sa = c.sec / 60.0 * twoPi;
            var p0 = hp(sa, -r * 0.18, 0.0);
            var p1 = hp(sa, r * 0.9, 0.0);
            dc.setColor(C_SECOND, Graphics.COLOR_TRANSPARENT);
            dc.setPenWidth(_r > 150 ? 2 : 1);
            dc.drawLine(p0[0], p0[1], p1[0], p1[1]);
        }
        var hub = (r * 0.045).toNumber();
        dc.setColor(0x24272B, Graphics.COLOR_TRANSPARENT);
        dc.fillCircle(_cx, _cy, hub);
        dc.setColor(0x8A9098, Graphics.COLOR_TRANSPARENT);
        dc.setPenWidth(1);
        dc.drawCircle(_cx, _cy, hub);
        dc.setColor(0x111111, Graphics.COLOR_TRANSPARENT);
        dc.fillCircle(_cx, _cy, hub / 3);
    }

    // AMOLED always-on: outline hands and thin value arcs only (< 10 % lit pixels).
    private function drawAod(dc as Graphics.Dc, c as System.ClockTime, pc as Number, pa as Number) as Void {
        var rArc = (_r * 0.905).toNumber();
        if (pc > 0) {
            dc.setColor(0x7A2E10, Graphics.COLOR_TRANSPARENT);
            arc(dc, 0, 0.0, pc / 100.0, rArc, 2);
        }
        if (pa > 0) {
            dc.setColor(0x16357A, Graphics.COLOR_TRANSPARENT);
            arc(dc, 1, 0.0, pa / 100.0, rArc, 2);
        }
        var r = _r.toFloat();
        var twoPi = Math.PI * 2;
        hand(dc, ((c.hour % 12) * 60 + c.min) / 720.0 * twoPi, r * 0.52, r * 0.08, r * 0.032, r * 0.018, true);
        hand(dc, c.min / 60.0 * twoPi, r * 0.86, r * 0.08, r * 0.026, r * 0.014, true);
    }
}
