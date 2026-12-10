import Toybox.Application;
import Toybox.Communications;
import Toybox.Lang;

// Fetches the latest message of the paired ntfy topic as plain text (protocol 2):
// "2;pub;cTs;c5;c5r;c7;c7r;aTs;a5;a5r;a7;a7r" -> [pub, cTs, c5, c5r, c7, c7r, aTs, a5, a5r, a7, a7r]
(:background)
class Fetcher {
    private var _cb as Method(code as Number, data as Array<Number> or Null) as Void;

    function initialize(cb as Method(code as Number, data as Array<Number> or Null) as Void) {
        _cb = cb;
    }

    function start() as Void {
        var code = Application.Properties.getValue("pairCode");
        if (!(code instanceof String) || code.length() < 6) {
            _cb.invoke(Store.ERR_NO_CODE, null);
            return;
        }
        var srv = Application.Properties.getValue("server");
        if (!(srv instanceof String) || srv.length() < 8) {
            srv = "https://ntfy.sh";
        }
        if (srv.substring(srv.length() - 1, srv.length()).equals("/")) {
            srv = srv.substring(0, srv.length() - 1);
        }
        Communications.makeWebRequest(
            srv + "/" + strip(code.toLower()) + "/raw",
            { "poll" => "1", "since" => "latest" },
            {
                :method => Communications.HTTP_REQUEST_METHOD_GET,
                :responseType => Communications.HTTP_RESPONSE_CONTENT_TYPE_TEXT_PLAIN
            },
            method(:onResponse)
        );
    }

    function onResponse(code as Number, data as Dictionary or String or Null) as Void {
        if (code != 200) {
            _cb.invoke(code, null);
            return;
        }
        // 200 with an empty body: ntfy has no cached message (PC agent off > 12 h).
        if (!(data instanceof String) || data.length() == 0) {
            _cb.invoke(Store.ERR_NO_DATA, null);
            return;
        }
        var arr = parse(data);
        _cb.invoke(arr == null ? Store.ERR_PARSE : 200, arr);
    }

    private function strip(s as String) as String {
        var out = "";
        var chars = s.toCharArray();
        for (var i = 0; i < chars.size(); i++) {
            var c = chars[i];
            if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9')) {
                out += c.toString();
            }
        }
        return out;
    }

    // Uses the first complete line (since=latest returns a single message).
    private function parse(s as String) as Array<Number> or Null {
        var n = Store.SIZE + 1;
        var fields = [] as Array<String>;
        var cur = "";
        var chars = s.toCharArray();
        for (var i = 0; i < chars.size(); i++) {
            var c = chars[i];
            if (c == ';') {
                fields.add(cur);
                cur = "";
            } else if (c == '\n') {
                if (cur.length() > 0 || fields.size() > 0) {
                    fields.add(cur);
                    cur = "";
                    if (fields.size() == n) {
                        break;
                    }
                }
                fields = [] as Array<String>;
            } else if (c != '\r') {
                cur += c.toString();
            }
        }
        if (fields.size() == n - 1) {
            fields.add(cur);
        }
        if (fields.size() != n || !fields[0].equals("2")) {
            return null;
        }
        var out = [] as Array<Number>;
        for (var i = 1; i < n; i++) {
            var v = fields[i].toNumber();
            if (v == null) {
                return null;
            }
            if ((i == 3 || i == 5 || i == 8 || i == 10) && (v < -1 || v > 100)) {
                return null;
            }
            out.add(v);
        }
        return out;
    }
}
