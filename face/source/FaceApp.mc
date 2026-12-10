import Toybox.Application;
import Toybox.Lang;
import Toybox.System;
import Toybox.WatchUi;

// Set when new data arrives so the face reloads Storage on its next draw.
var gDirty as Boolean = true;

(:background)
class FaceApp extends Application.AppBase {

    function initialize() {
        AppBase.initialize();
    }

    function getServiceDelegate() as [System.ServiceDelegate] {
        return [new LimitsService()];
    }

    function getInitialView() as [WatchUi.Views] or [WatchUi.Views, WatchUi.InputDelegates] {
        Sched.register(false);
        return [new FaceView()];
    }

    function onBackgroundData(data as Application.PersistableType) as Void {
        Store.save(data);
        Sched.register(false); // switches a one-shot first fetch to the periodic schedule
        gDirty = true;
        WatchUi.requestUpdate();
    }

    function onSettingsChanged() as Void {
        Sched.register(true);
        Store.clearStatus();
        gDirty = true;
        WatchUi.requestUpdate();
    }
}

// The face publishes no complications.
(:background, :glance)
module Hooks {
    function afterSave() as Void {
    }
}
