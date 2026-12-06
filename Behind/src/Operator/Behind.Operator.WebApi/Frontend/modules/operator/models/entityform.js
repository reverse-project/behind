define(["ko", "modules/operator/models/numbers"], function (ko, numbers) {
    var choices = {
        "operator.http.request": { method: ["GET", "HEAD", "POST", "PUT", "PATCH", "DELETE"] },
        "operator.generator.random-text": { alphabet: ["alphanumeric", "letters", "lowercase", "uppercase", "digits", "hex", "custom"] },
        "operator.transform.merge": { mode: ["list", "concat"] },
        "operator.transform.regex-filter": { mode: ["include", "exclude"] },
        "operator.transform.template": { escape: ["none", "sql-string", "sql-identifier", "json"] },
        "operator.transform.hash": { encoding: ["hex", "hex-upper", "base64", "base64url"] },
        "operator.transform.hash-base64": { encoding: ["hex", "hex-upper", "base64", "base64url"] },
        "operator.transform.hash-base64.execution": { encoding: ["hex", "hex-upper", "base64", "base64url"] },
        "operator.transform.hmac": { encoding: ["hex", "hex-upper", "base64", "base64url"] },
        "operator.transform.convert": {
            format: ["base64", "base64url", "hex", "url", "form-url", "html", "json-string"],
            direction: ["encode", "decode"]
        },
        "operator.transform.json": { function: ["validate", "validate-schema", "parse", "minify", "beautify"] },
        "operator.transform.xml": { function: ["validate", "validate-schema", "validate-dtd", "validate-standalone-dtd", "parse", "minify", "beautify"] },
        "operator.transform.compression": { format: ["zip", "tar", "gzip", "tar-gz", "xz", "tar-xz"] },
        "operator.transform.decompression": { format: ["zip", "tar", "gzip", "tar-gz", "xz", "tar-xz"] }
    };
    function parse(payload) {
        try { return numbers.parse(payload()); } catch (_) { return null; }
    }
    function literal(type) {
        if (type === "textList" || type === "list") { return { kind: type, values: [] }; }
        if (type === "object") { return { kind: type, values: {} }; }
        if (type === "secret") { return { kind: type, provider: "", key: "" }; }
        if (type === "number") { return { kind: type, value: numbers.raw("0") }; }
        if (type === "boolean") { return { kind: type, value: false }; }
        return { kind: type, value: "" };
    }
    function listEditor(initial, changed) {
        var editor = { items: ko.observableArray([]) };
        function item(value) {
            var entry = ko.observable(value);
            entry.subscribe(function () { changed(editor.items().map(function (value) { return value(); })); });
            return entry;
        }
        editor.set = function (values) { editor.items(values.map(item)); };
        editor.add = function () { editor.items.push(item("")); changed(editor.items().map(function (value) { return value(); })); };
        editor.remove = function (entry) { editor.items.remove(entry); changed(editor.items().map(function (value) { return value(); })); };
        editor.set(initial);
        return editor;
    }
    return function (payload) {
        var updating = false;
        var ports = ko.observableArray([]);
        var fixtureMode = ko.observable("advanced");
        var fixtureText = ko.observable("");
        function write(value) {
            updating = true;
            payload(numbers.stringify(value));
            updating = false;
        }
        var fixtureList = listEditor([], function (values) { write({ kind: "textList", values: values }); });
        fixtureText.subscribe(function (value) { if (!updating) { write({ kind: "text", value: value }); } });
        fixtureMode.subscribe(function (mode) {
            if (updating) { return; }
            if (mode === "list") {
                var previous = parse(payload);
                var values = previous && previous.kind === "text" ? [previous.value] : [];
                fixtureList.set(values);
                write({ kind: "textList", values: values });
            } else if (mode === "text") {
                var value = fixtureList.items().map(function (item) { return item(); }).join("\n");
                updating = true; fixtureText(value); updating = false;
                write({ kind: "text", value: value });
            }
        });
        function makePort(port, capability) {
            var entry = { port: port, choices: (choices[capability.key] || choices[capability.key.replace(/\.execution$/, "")] || {})[port.name] || [],
                present: ko.observable(false), supported: ko.observable(false),
                text: ko.observable(""), checked: ko.observable(false), provider: ko.observable(""),
                key: ko.observable(""), numberInvalid: ko.observable(false) };
            var list = listEditor([], function (values) { change(function (value) { value.values = values; }); });
            entry.items = list.items;
            entry.addItem = list.add;
            entry.removeItem = list.remove;
            function change(action) {
                if (updating) { return; }
                var object = parse(payload);
                if (!object || Array.isArray(object) || typeof object !== "object" || !object[port.name]) { return; }
                action(object[port.name]);
                write(object);
            }
            entry.text.subscribe(function (value) {
                if (updating) { return; }
                if (port.type === "number") {
                    try { value = numbers.raw(value); entry.numberInvalid(false); }
                    catch (_) { entry.numberInvalid(true); return; }
                }
                change(function (literal) { literal.value = value; });
            });
            entry.checked.subscribe(function (value) { change(function (literal) { literal.value = value; }); });
            entry.provider.subscribe(function (value) { change(function (literal) { literal.provider = value; }); });
            entry.key.subscribe(function (value) { change(function (literal) { literal.key = value; }); });
            entry.add = function () {
                var object = parse(payload);
                if (!object || Array.isArray(object) || typeof object !== "object") { return; }
                Object.defineProperty(object, port.name, { value: literal(port.type), enumerable: true, configurable: true, writable: true });
                write(object); updating = true; entry.sync(object); updating = false;
            };
            entry.remove = function () {
                var object = parse(payload);
                if (!object || Array.isArray(object) || typeof object !== "object") { return; }
                delete object[port.name]; write(object); updating = true; entry.sync(object); updating = false;
            };
            entry.sync = function (object) {
                var value = object && Object.prototype.hasOwnProperty.call(object, port.name) ? object[port.name] : null;
                entry.present(!!object && Object.prototype.hasOwnProperty.call(object, port.name));
                var supported = value && value.kind === port.type &&
                    (["text", "date", "time", "dateTime"].includes(port.type) && typeof value.value === "string" ||
                    port.type === "number" && (numbers.isRaw(value.value) || typeof value.value === "number") ||
                    port.type === "boolean" && typeof value.value === "boolean" ||
                    port.type === "textList" && Array.isArray(value.values) && value.values.every(function (item) { return typeof item === "string"; }) ||
                    port.type === "secret" && typeof value.provider === "string" && typeof value.key === "string");
                entry.supported(!!supported);
                entry.numberInvalid(false);
                if (!supported) { return; }
                if (port.type === "textList") { list.set(value.values); }
                else if (port.type === "boolean") { entry.checked(value.value); }
                else if (port.type === "secret") { entry.provider(value.provider); entry.key(value.key); }
                else { entry.text(String(value.value)); }
            };
            return entry;
        }
        function sync() {
            var value = parse(payload);
            updating = true;
            if (value && value.kind === "text" && typeof value.value === "string") {
                fixtureMode("text"); fixtureText(value.value);
            } else if (value && value.kind === "textList" && Array.isArray(value.values) &&
                value.values.every(function (item) { return typeof item === "string"; })) {
                fixtureMode("list"); fixtureList.set(value.values);
            } else { fixtureMode("advanced"); }
            ports().forEach(function (entry) { entry.sync(value); });
            updating = false;
        }
        var subscription = payload.subscribe(function () { if (!updating) { sync(); } });
        return {
            fixtureMode: fixtureMode, fixtureText: fixtureText, fixtureList: fixtureList,
            ports: ports,
            setCapability: function (capability) {
                ports(capability ? capability.inputs.map(function (port) { return makePort(port, capability); }) : []);
                sync();
            },
            invalid: function () { return ports().some(function (entry) { return entry.numberInvalid(); }); },
            dispose: function () { subscription.dispose(); }
        };
    };
});
