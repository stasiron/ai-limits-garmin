import Toybox.Application;
import Toybox.Background;
import Toybox.Lang;
import Toybox.System;
import Toybox.Time;

// Background service shared by the app and the watch face: one tiny HTTPS GET via the phone.
(:background)
class LimitsService extends System.ServiceDelegate {

    function initialize() {
        ServiceDelegate.initialize();
    }

    function onTemporalEvent() as Void {
        new Fetcher(method(:onDone)).start();
    }

    function onDone(code as Number, data as Array<Number> or Null) as Void {
        var result = data != null ? data : code;
        // Save right here (Storage is writable in background on API 3.2+), so views and
        // complications are current even if the app/face process is not running.
        var v = System.getDeviceSettings().monkeyVersion;
        if (v[0] > 3 || (v[0] == 3 && v[1] >= 2)) {
            Store.save(result);
        }
        Background.exit(result);
    }
}

(:glance)
module Sched {
    // Registers the periodic fetch. On first install (never fetched) a one-shot "now" event
    // runs first, so the face/app has data right away instead of after the full interval.
    function register(force as Boolean) as Void {
        var cur = Background.getTemporalEventRegisteredTime();
        if (cur == null && Application.Storage.getValue("f") == null) {
            Background.registerForTemporalEvent(Time.now());
            return;
        }
        if (!force && cur != null && !(cur instanceof Time.Moment)) {
            return;
        }
        var m = Application.Properties.getValue("interval");
        if (!(m instanceof Number) || m < 5) {
            m = 30;
        }
        Background.registerForTemporalEvent(new Time.Duration((m as Number) * 60));
    }
}
