import Toybox.Application;
import Toybox.Background;
import Toybox.Lang;
import Toybox.System;
import Toybox.Time;
import Toybox.WatchUi;

// Battery model: no timers, no sensors. A temporal background event (default every 30 min)
// does one tiny HTTPS GET through the phone; views only read Storage and draw once.
(:background)
class AiLimitsApp extends Application.AppBase {

    function initialize() {
        AppBase.initialize();
    }

    function getServiceDelegate() as [System.ServiceDelegate] {
        return [new LimitsService()];
    }

    function getInitialView() as [WatchUi.Views] or [WatchUi.Views, WatchUi.InputDelegates] {
        schedule(false);
        Store.publishComplications();
        var v = new MainView();
        return [v, new MainDelegate(v)];
    }

    (:glance)
    function getGlanceView() as [WatchUi.GlanceView] or [WatchUi.GlanceView, WatchUi.GlanceViewDelegate] or Null {
        schedule(false);
        return [new LimitsGlance()];
    }

    function onBackgroundData(data as Application.PersistableType) as Void {
        Store.save(data);
        WatchUi.requestUpdate();
    }

    function onSettingsChanged() as Void {
        schedule(true);
        // A new pairing code must not keep showing the old "enter code" error.
        Store.clearStatus();
        if (gMainView != null) {
            (gMainView as MainView).refresh();
        }
        WatchUi.requestUpdate();
    }

    // Registers the periodic fetch once; re-registers only when settings change.
    (:glance)
    function schedule(force as Boolean) as Void {
        if (!force && Background.getTemporalEventRegisteredTime() != null) {
            return;
        }
        var m = Application.Properties.getValue("interval");
        if (!(m instanceof Number) || m < 5) {
            m = 30;
        }
        Background.registerForTemporalEvent(new Time.Duration((m as Number) * 60));
    }
}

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
        // Save + refresh complications right here, so Face It values stay current
        // even if the app is never opened (Storage is writable in background on API 3.2+).
        var v = System.getDeviceSettings().monkeyVersion;
        if (v[0] > 3 || (v[0] == 3 && v[1] >= 2)) {
            Store.save(result);
        }
        Background.exit(result);
    }
}
