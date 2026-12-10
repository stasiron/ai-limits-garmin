import Toybox.Application;
import Toybox.Graphics;
import Toybox.Lang;
import Toybox.Time;
import Toybox.WatchUi;

// The open main view, so onSettingsChanged can trigger a refresh.
var gMainView as MainView or Null = null;

(:glance)
module Ui {
    const STALE = 7200; // s: source data older than this is shown with a gray label

    function color(p as Number) as Number {
        if (p < 0) {
            return Graphics.COLOR_DK_GRAY;
        }
        if (p < 50) {
            return 0x55FF55;
        }
        if (p < 80) {
            return 0xFFFF00;
        }
        if (p < 95) {
            return 0xFF8800;
        }
        return 0xFF2222;
    }
}

class MainView extends WatchUi.View {
    var loading as Boolean = false;
    // Layout, computed in onUpdate.
    private var _font as Graphics.FontType = Graphics.FONT_XTINY;
    private var _fh as Number = 0;
    private var _barH as Number = 4;
    private var _block as Number = 0;
    private var _x0 as Number = 0;
    private var _x1 as Number = 0;

    function initialize() {
        View.initialize();
    }

    function onShow() as Void {
        gMainView = self;
        // Opening the app is the moment the user cares: refresh if data is older than 10 min.
        var f = Application.Storage.getValue("f");
        // Also refresh when there is no valid data (e.g. old format after an app update).
        if (!(f instanceof Number) || Time.now().value() - f > 600 || Store.data() == null) {
            refresh();
        }
    }

    function onHide() as Void {
        gMainView = null;
    }

    function refresh() as Void {
        if (loading) {
            return;
        }
        loading = true;
        WatchUi.requestUpdate();
        new Fetcher(method(:onDone)).start();
    }

    function onDone(code as Number, data as Array<Number> or Null) as Void {
        loading = false;
        Store.save(data != null ? data : code);
        WatchUi.requestUpdate();
    }

    function onUpdate(dc as Graphics.Dc) as Void {
        var w = dc.getWidth();
        var h = dc.getHeight();
        dc.setColor(Graphics.COLOR_WHITE, Graphics.COLOR_BLACK);
        dc.clear();

        var d = Store.data();
        var err = Store.error();
        var font = Graphics.FONT_XTINY;
        var fh = dc.getFontHeight(font);

        if (err == Store.ERR_NO_CODE) {
            dc.setColor(Graphics.COLOR_WHITE, Graphics.COLOR_TRANSPARENT);
            var msg = WatchUi.loadResource(Rez.Strings.NoCode) as String;
            if (Graphics has :fitTextToArea) {
                msg = Graphics.fitTextToArea(msg, font, w * 7 / 10, h / 2, true);
            }
            dc.drawText(w / 2, h / 2, font, msg, Graphics.TEXT_JUSTIFY_CENTER | Graphics.TEXT_JUSTIFY_VCENTER);
            return;
        }

        _font = font;
        _fh = fh;
        _barH = h / 45 < 4 ? 4 : h / 45;
        _block = fh + _barH + h / 60;
        _x0 = w * 15 / 100;
        _x1 = w - _x0;
        var y = (h - (3 * fh + 4 * _block)) / 2;

        y = section(dc, "CLAUDE", 0xE8783C, Store.age(d, 0), y);
        y = row(dc, d, 0, "5h", y);
        y = row(dc, d, 1, "7d", y);
        y = section(dc, "ANTIGRAVITY", 0x4285F4, Store.age(d, 1), y);
        y = row(dc, d, 2, "5h", y);
        y = row(dc, d, 3, "7d", y);

        dc.setColor(Graphics.COLOR_LT_GRAY, Graphics.COLOR_TRANSPARENT);
        dc.drawText(w / 2, y, font, footer(d, err), Graphics.TEXT_JUSTIFY_CENTER);
    }

    // Header with the age of that source's data as read on the PC (e.g. "ANTIGRAVITY   3h05").
    private function section(dc as Graphics.Dc, t as String, c as Number, age as Number, y as Number) as Number {
        dc.setColor(c, Graphics.COLOR_TRANSPARENT);
        dc.drawText(_x0, y, _font, t, Graphics.TEXT_JUSTIFY_LEFT);
        dc.setColor(age > Ui.STALE ? 0xFF8800 : Graphics.COLOR_LT_GRAY, Graphics.COLOR_TRANSPARENT);
        dc.drawText(_x1, y, _font, Store.fmtDur(age), Graphics.TEXT_JUSTIFY_RIGHT);
        return y + _fh;
    }

    private function row(dc as Graphics.Dc, d as Array<Number> or Null, k as Number, label as String, y as Number) as Number {
        var x0 = _x0;
        var x1 = _x1;
        var font = _font;
        var p = Store.pct(d, k);
        var c = Ui.color(p);
        dc.setColor(Graphics.COLOR_WHITE, Graphics.COLOR_TRANSPARENT);
        dc.drawText(x0, y, font, label, Graphics.TEXT_JUSTIFY_LEFT);
        dc.setColor(c, Graphics.COLOR_TRANSPARENT);
        var ps = Store.fmtPct(p);
        dc.drawText(x1, y, font, ps, Graphics.TEXT_JUSTIFY_RIGHT);
        var r = Store.fmtDur(Store.resetIn(d, k));
        if (r.length() > 0) {
            dc.setColor(Graphics.COLOR_LT_GRAY, Graphics.COLOR_TRANSPARENT);
            dc.drawText(x1 - dc.getTextWidthInPixels(ps + " ", font), y, font, r, Graphics.TEXT_JUSTIFY_RIGHT);
        }
        var by = y + _fh;
        var bw = x1 - x0;
        dc.setColor(Graphics.COLOR_DK_GRAY, Graphics.COLOR_TRANSPARENT);
        dc.fillRectangle(x0, by, bw, _barH);
        if (p > 0) {
            dc.setColor(c, Graphics.COLOR_TRANSPARENT);
            dc.fillRectangle(x0, by, bw * p / 100, _barH);
        }
        return y + _block;
    }

    private function footer(d as Array<Number> or Null, err as Number) as String {
        if (loading) {
            return "...";
        }
        if (err == Store.ERR_NO_DATA) {
            return WatchUi.loadResource(Rez.Strings.NoData) as String;
        }
        if (err != 0) {
            return (WatchUi.loadResource(Rez.Strings.Err) as String) + " " + err.toString();
        }
        if (d == null) {
            return WatchUi.loadResource(Rez.Strings.Never) as String;
        }
        return "";
    }
}

class MainDelegate extends WatchUi.BehaviorDelegate {
    private var _v as MainView;

    function initialize(v as MainView) {
        BehaviorDelegate.initialize();
        _v = v;
    }

    function onSelect() as Boolean {
        _v.refresh();
        return true;
    }
}

(:glance)
class LimitsGlance extends WatchUi.GlanceView {

    function initialize() {
        GlanceView.initialize();
    }

    function onUpdate(dc as Graphics.Dc) as Void {
        var d = Store.data();
        var font = (Graphics has :FONT_GLANCE) ? Graphics.FONT_GLANCE : Graphics.FONT_XTINY;
        var fh = dc.getFontHeight(font);
        var y = (dc.getHeight() - 2 * fh) / 2;
        line(dc, "CL", d, 0, y, font);
        line(dc, "AG", d, 1, y + fh, font);
    }

    // "CL  42%  13%" : 5h and weekly, colored by level.
    // s: source 0 = Claude, 1 = Antigravity. Gray label = data not refreshed on the PC for 2 h.
    private function line(dc as Graphics.Dc, label as String, d as Array<Number> or Null, s as Number,
                          y as Number, font as Graphics.FontType) as Void {
        var x = 0;
        var k = s * 2;
        dc.setColor(Store.age(d, s) > Ui.STALE ? Graphics.COLOR_DK_GRAY : Graphics.COLOR_WHITE, Graphics.COLOR_TRANSPARENT);
        dc.drawText(x, y, font, label, Graphics.TEXT_JUSTIFY_LEFT);
        // Right-aligned columns: 5h ends at 56 %, weekly at 80 % of the glance width.
        for (var i = 0; i < 2; i++) {
            var p = Store.pct(d, k + i);
            dc.setColor(Ui.color(p), Graphics.COLOR_TRANSPARENT);
            x = dc.getWidth() * (i == 0 ? 56 : 80) / 100;
            dc.drawText(x, y, font, Store.fmtPct(p), Graphics.TEXT_JUSTIFY_RIGHT);
        }
    }
}
