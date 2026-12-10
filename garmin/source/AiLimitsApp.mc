import Toybox.Application;
import Toybox.Lang;
import Toybox.System;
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
        Sched.register(false);
        Hooks.afterSave();
        var v = new MainView();
        return [v, new MainDelegate(v)];
    }

    (:glance)
    function getGlanceView() as [WatchUi.GlanceView] or [WatchUi.GlanceView, WatchUi.GlanceViewDelegate] or Null {
        Sched.register(false);
        return [new LimitsGlance()];
    }

    function onBackgroundData(data as Application.PersistableType) as Void {
        Store.save(data);
        Sched.register(false); // switches a one-shot first fetch to the periodic schedule
        WatchUi.requestUpdate();
    }

    function onSettingsChanged() as Void {
        Sched.register(true);
        // A new pairing code must not keep showing the old "enter code" error.
        Store.clearStatus();
        if (gMainView != null) {
            (gMainView as MainView).refresh();
        }
        WatchUi.requestUpdate();
    }
}
