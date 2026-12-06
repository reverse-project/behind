define(function () {
    var brand = Symbol("operator-number");
    var numberPattern = /^-?(?:0|[1-9]\d*)(?:\.\d+)?(?:[eE][+-]?\d+)?$/;
    var sequence = 0;

    function raw(text) {
        if (typeof text !== "string" || !numberPattern.test(text)) {
            throw new Error("invalid-number");
        }
        return { [brand]: true, text: text, toString: function () { return this.text; } };
    }

    function isRaw(value) {
        return !!value && typeof value === "object" && value[brand] === true;
    }

    function prefixFor(text) {
        var prefix;
        do {
            prefix = "__operator_number_" + sequence++ + "_";
        } while (text.indexOf(prefix) >= 0);
        return prefix;
    }

    function parse(text) {
        var prefix = prefixFor(JSON.stringify(JSON.parse(text)));
        var tokens = [];
        var replaced = text.replace(/"(?:\\.|[^"\\])*"|-?(?:0|[1-9]\d*)(?:\.\d+)?(?:[eE][+-]?\d+)?/g, function (match) {
            if (match[0] === '"') {
                return match;
            }
            var index = tokens.push(match) - 1;
            return '"' + prefix + index + '"';
        });
        return JSON.parse(replaced, function (key, value) {
            if (typeof value !== "string" || !value.startsWith(prefix)) {
                return value;
            }
            var index = Number(value.slice(prefix.length));
            if (!Number.isInteger(index) || index < 0 || index >= tokens.length || String(index) !== value.slice(prefix.length)) {
                throw new Error("Invalid numeric token.");
            }
            return raw(tokens[index]);
        });
    }

    function stringify(value) {
        var withoutNumbers = JSON.stringify(value, function (key, item) { return isRaw(item) ? null : item; });
        var prefix = prefixFor(withoutNumbers);
        var tokens = [];
        var text = JSON.stringify(value, function (key, item) {
            return isRaw(item) ? prefix + (tokens.push(item.text) - 1) : item;
        });
        return text.replace(new RegExp('"' + prefix + '(\\d+)"', "g"), function (match, index) {
            return tokens[Number(index)];
        });
    }

    function next(value) {
        var text = String(value);
        if (!/^(?:0|[1-9]\d*)$/.test(text)) {
            throw new Error("invalid-number");
        }
        var result = BigInt(text) + 1n;
        if (result > 9223372036854775807n) {
            throw new Error("invalid-number");
        }
        return raw(String(result));
    }

    return { raw: raw, isRaw: isRaw, parse: parse, stringify: stringify, next: next };
});
