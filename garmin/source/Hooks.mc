import Toybox.Lang;

// App-specific: publish the 4 complications (Face It / CIQ faces) after every save.
(:background, :glance)
module Hooks {
    function afterSave() as Void {
        if (!(Toybox has :Complications)) {
            return;
        }
        var d = Store.data();
        for (var k = 0; k < 4; k++) {
            var p = Store.pct(d, k);
            Toybox.Complications.updateComplication(k, {
                :value => p < 0 ? null : p,
                :unit => "%"
            });
        }
    }
}
