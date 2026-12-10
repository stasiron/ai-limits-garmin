import Toybox.Application;
import Toybox.Lang;
import Toybox.Time;

// Data array "d" (protocol 2): [pubTs, cTs, c5, c5r, c7, c7r, aTs, a5, a5r, a7, a7r]
//   xTs = when the PC last read that source (0 = never), values in %, -1 = unknown, resets = unix s.
// Storage keys: "d" data, "e" last error code (0 = ok), "f" last fetch attempt.
// Graphics-free so it also runs in the background service (complications refresh without the app).
(:background, :glance)
module Store {
    const ERR_NO_CODE = -1001;
    const ERR_PARSE = -1002;
    const ERR_NO_DATA = -1003;
    const SIZE = 11;

    // Saves a fetch result. Safe in background on API >= 3.2 (Storage writable there).
    function save(data as Application.PersistableType) as Void {
        if (!(Toybox.Application has :Storage)) {
            return;
        }
        if (data instanceof Array) {
            Application.Storage.setValue("d", data);
            Application.Storage.setValue("e", 0);
        } else if (data instanceof Number) {
            Application.Storage.setValue("e", data);
        }
        Application.Storage.setValue("f", Time.now().value());
        publishComplications();
    }

    function clearStatus() as Void {
        Application.Storage.deleteValue("e");
        Application.Storage.deleteValue("f");
    }

    function data() as Array<Number> or Null {
        if (!(Toybox.Application has :Storage)) {
            return null;
        }
        var d = Application.Storage.getValue("d");
        return (d instanceof Array && d.size() == SIZE) ? d as Array<Number> : null;
    }

    function error() as Number {
        var e = Application.Storage.getValue("e");
        return e instanceof Number ? e : 0;
    }

    // k: 0 = Claude 5h, 1 = Claude week, 2 = Antigravity 5h, 3 = Antigravity week.
    function base(k as Number) as Number {
        return (k < 2 ? 2 : 7) + (k % 2) * 2;
    }

    // Percent or -1. A window whose reset time passed is 0 % even if the PC is off.
    function pct(d as Array<Number> or Null, k as Number) as Number {
        if (d == null) {
            return -1;
        }
        var v = d[base(k)];
        var r = d[base(k) + 1];
        if (v < 0) {
            return -1;
        }
        if (r > 0 && Time.now().value() >= r) {
            return 0;
        }
        return v;
    }

    // Seconds until the window resets, or -1.
    function resetIn(d as Array<Number> or Null, k as Number) as Number {
        if (d == null) {
            return -1;
        }
        var r = d[base(k) + 1];
        var left = r - Time.now().value();
        return (r > 0 && left > 0) ? left : -1;
    }

    // Age in seconds of source s (0 = Claude, 1 = Antigravity) as read on the PC, or -1.
    function age(d as Array<Number> or Null, s as Number) as Number {
        if (d == null) {
            return -1;
        }
        var ts = d[s == 0 ? 1 : 6];
        return ts > 0 ? Time.now().value() - ts : -1;
    }

    function fmtPct(p as Number) as String {
        return p < 0 ? "--" : p.toString() + "%";
    }

    function fmtDur(s as Number) as String {
        if (s < 0) {
            return "";
        }
        var m = s / 60;
        if (m < 60) {
            return m.toString() + "m";
        }
        var h = m / 60;
        if (h < 48) {
            return h.toString() + "h" + (m % 60).format("%02d");
        }
        return (h / 24).toString() + "d" + (h % 24).toString() + "h";
    }

    function publishComplications() as Void {
        if (!(Toybox has :Complications)) {
            return;
        }
        var d = data();
        for (var k = 0; k < 4; k++) {
            var p = pct(d, k);
            Toybox.Complications.updateComplication(k, {
                :value => p < 0 ? null : p,
                :unit => "%"
            });
        }
    }
}
