const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const root = process.argv[2];
const ko = require(path.join(root, "libraries/knockout.min.js"));

let Editor;
vm.runInNewContext(fs.readFileSync(path.join(root, "viewmodels/opentelemetrysettings.js"), "utf8"), {
    define: (names, factory) => { Editor = factory(ko, {}); },
    URL
});

const exporter = () => ({ isEnabled: false, endpoint: "", protocol: null, instruments: [] });
const data = () => ({
    serviceName: "service", isEnabled: true, protocols: ["Grpc"], traces: exporter(), metrics: exporter(),
    logging: { ...exporter(), includeFormattedMessage: null, includeScopes: true, parseStateValues: false }
});
const canEdit = ko.observable(true);
const editor = new Editor(canEdit);
let config = data();
editor.apply(config);
assert.equal(editor.canSave(), true);
assert.equal(Object.hasOwn(editor.request().logging, "filter"), false);
assert.equal(editor.request().logging.includeFormattedMessage, null);
assert.equal(editor.request().logging.includeScopes, true);
assert.equal(editor.request().logging.parseStateValues, false);

config = data();
config.logging.filter = null;
editor.apply(config);
assert.equal(editor.request().logging.filter, null);
let logging = editor.logging();
logging.filterEnabled(true);
assert.equal(JSON.stringify(editor.request().logging.filter), '{"default":null,"overrides":[]}');
logging.filterDefault("Warning");
logging.addFilterOverride();
assert.equal(editor.canSave(), false);
let first = logging.filterOverrides()[0];
first.source(" Microsoft.AspNetCore ");
first.level("Error");
assert.equal(editor.canSave(), true);
logging.addFilterOverride();
let second = logging.filterOverrides()[1];
second.source("microsoft.aspnetcore");
assert.equal(editor.canSave(), false);
second.source("System");
second.level("invalid");
assert.equal(editor.canSave(), false);
second.level("None");
assert.equal(editor.canSave(), true);
assert.equal(JSON.stringify(editor.request().logging.filter),
    '{"default":"Warning","overrides":[{"source":"Microsoft.AspNetCore","level":"Error"},{"source":"System","level":"None"}]}');
logging.removeFilterOverride(second);
assert.equal(logging.filterOverrides().length, 1);
logging.filterDefault("invalid");
assert.equal(editor.canSave(), false);
logging.filterEnabled(false);
assert.equal(editor.canSave(), true);
assert.equal(editor.request().logging.filter, null);
canEdit(false);
assert.equal(editor.canSave(), false);
canEdit(true);

config = data();
config.logging.filter = { default: null, overrides: [{ source: "Behind", level: "Debug" }] };
editor.apply(config);
assert.equal(editor.canSave(), true);
assert.equal(JSON.stringify(editor.request().logging.filter), JSON.stringify(config.logging.filter));
editor.apply(data());
assert.equal(editor.logging().filterEnabled(), false);
assert.equal(editor.logging().filterOverrides().length, 0);

config = data();
config.logging.filter = { default: null, overrides: [null, { source: null, level: "Warning" }] };
editor.apply(config);
assert.equal(editor.canSave(), false);
logging = editor.logging();
assert.equal(logging.filterOverrides()[0].source(), "");
assert.equal(logging.filterOverrides()[0].level(), "");
assert.equal(logging.filterOverrides()[1].source(), "");
logging.filterOverrides()[0].source("First");
logging.filterOverrides()[0].level("Error");
logging.filterOverrides()[1].source("Second");
assert.equal(editor.canSave(), true);
assert.equal(JSON.stringify(editor.request().logging.filter),
    '{"default":null,"overrides":[{"source":"First","level":"Error"},{"source":"Second","level":"Warning"}]}');

const view = fs.readFileSync(path.join(root, "views/settings.html"), "utf8");
for (const binding of ["checked: filterEnabled", "value: filterDefault", "foreach: filterOverrides",
    "click: addFilterOverride", "click: $parent.removeFilterOverride", "visible: !isFilterValid()"]) {
    assert.ok(view.includes(binding), binding);
}
for (const locale of ["en-US", "hu-HU"]) {
    const messages = JSON.parse(fs.readFileSync(path.join(root, "locales", locale + ".json"), "utf8")).messages;
    for (const key of ["filterEnabled", "filterHelp", "filterCategories", "filterCategory",
        "filterCategoryPlaceholder", "filterAdd", "filterInvalid"]) {
        assert.ok(messages["settings.opentelemetry." + key], locale + ": " + key);
    }
}
