define(["models/contentlocale", "models/i18n"], function (contentLocale, i18n) {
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

    function choices() {
        var known = Object.create(null);
        var locales = contentLocale.locales().map(function (locale) {
            var code = locale.code;
            var name = typeof locale.name === "string" && locale.name.trim()
                ? locale.name.trim() : code;
            known[code.toLowerCase()] = true;
            return { code: code, label: name.toLowerCase() === code.toLowerCase()
                ? code : name + " (" + code + ")" };
        });
        return locales.concat(additionalLanguages().filter(function (locale) { return !known[locale.code]; }));
    }

    function label(code) {
        var match = choices().find(function (option) { return option.code.toLowerCase() === code.toLowerCase(); });
        return match ? match.label : code;
    }

    return { choices: choices, label: label };
});
