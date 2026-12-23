define(["models/i18n"], function (i18n) {
    var cache = Object.create(null);
    function additionalLanguages() {
        var locale = i18n.locale();
        if (cache[locale]) { return cache[locale]; }
        var names = new Intl.DisplayNames(locale, { type: "language" });
        var additional = [];
        for (var first = 97; first <= 122; first++) {
            for (var second = 97; second <= 122; second++) {
                var code = String.fromCharCode(first, second);
                var name = names.of(code);
                if (name && name.toLowerCase() !== code) {
                    additional.push({ code: code, label: name + " (" + code + ")" });
                }
            }
        }
        additional.sort(function (a, b) { return a.label.localeCompare(b.label, locale); });
        cache[locale] = additional;
        return additional;
    }

    function label(code) {
        var match = additionalLanguages().find(function (option) { return option.code.toLowerCase() === code.toLowerCase(); });
        if (match) { return match.label; }
        try {
            var name = new Intl.DisplayNames(i18n.locale(), { type: "language" }).of(code);
            return name && name.toLowerCase() !== code.toLowerCase() ? name + " (" + code + ")" : code;
        } catch (error) {
            if (!(error instanceof RangeError)) { throw error; }
            return code;
        }
    }

    return { choices: additionalLanguages, label: label };
});
