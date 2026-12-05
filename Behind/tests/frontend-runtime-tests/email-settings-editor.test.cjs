const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const { test } = require("node:test");

const core = path.resolve(__dirname, "../../src/Core/Behind.Core.WebApi/Frontend");
const ko = require(path.join(core, "libraries/knockout.min.js"));

function setup() {
    const saved = [];
    const canEdit = ko.observable(true);
    const settings = { saveEmail: async request => { saved.push(request); return { ok: true }; } };
    let Editor;
    vm.runInNewContext(fs.readFileSync(path.join(core, "viewmodels/emailsettings.js"), "utf8"), {
        define(names, factory) { Editor = factory(ko, settings, { t: key => key }); }, Promise
    });
    const view = new Editor(canEdit);
    view.apply({
        providers: ["Smtp"], authenticationTypes: ["No"], provider: "Smtp",
        smtp: { server: "smtp.example.com", port: 25, ssl: true, from: "", authentication: "No",
            username: "", passwordMask: "", templates: {
                Confirmation: '<table style="color:red"><tr><td><a href="{{Link}}">Hi</a></td></tr></table>'
            } },
        defaultTemplates: { Confirmation: "<p>{{Link}}</p>", Reset: "<p>{{Code}}</p>" }
    });
    return { view, canEdit, saved };
}

test("switching modes and saving without edits preserves raw HTML and built-in fallback", async () => {
    const { view, saved } = setup();
    const [existing, fallback] = view.templates();
    const original = existing.value();
    assert.equal(existing.mode(), "html");
    assert.equal(fallback.value(), "");
    assert.equal(fallback.placeholder, "<p>{{Code}}</p>");
    existing.mode("visual");
    fallback.mode("visual");
    existing.mode("html");
    fallback.mode("html");
    await view.save();
    assert.equal(saved[0].smtp.templates.Confirmation, original);
    assert.equal(Object.hasOwn(saved[0].smtp.templates, "Reset"), false);
    fallback.richValue("<p>Custom {{Code}}</p>");
    assert.equal(view.request().smtp.templates.Reset, "<p>Custom {{Code}}</p>");
    fallback.richValue("");
    assert.equal(Object.hasOwn(view.request().smtp.templates, "Reset"), false);
    fallback.useDefault();
    assert.equal(view.request().smtp.templates.Reset, "<p>{{Code}}</p>");
});

test("permission loss prevents visual writes and saves", async () => {
    const { view, canEdit, saved } = setup();
    const template = view.templates()[0];
    const original = template.value();
    canEdit(false);
    template.richValue("<p>changed</p>");
    template.useDefault();
    assert.equal(template.value(), original);
    assert.equal((await view.save()).ok, false);
    assert.equal(saved.length, 0);
});

test("available parameters come from each built-in template, not the custom HTML", () => {
    const { view } = setup();
    view.apply({
        providers: ["Smtp"], authenticationTypes: ["No"], provider: "Smtp",
        smtp: { server: "smtp.example.com", port: 25, ssl: true, from: "", authentication: "No",
            username: "", passwordMask: "", templates: { ConfirmationEmail: "{{Unknown}}" } },
        defaultTemplates: {
            ConfirmationEmail: '<p>{{Email}} <a href="{{ConfirmationLink}}">{{Email}}</a></p>',
            PasswordResetCodeEmail: "<p>{{Email}} {{ResetCode}}</p>",
            PasswordResetLinkEmail: '<p>{{Email}} <a href="{{ResetLink}}">reset</a></p>',
            MagicLinkEmail: '<p>{{Email}} <a href="{{MagicLink}}">sign in</a></p>',
            EmailSignInAlert: "<p>{{RemoteIp}} {{UserAgent}}</p>",
            NoParameters: "<p>Nothing to replace</p>"
        }
    });

    assert.deepEqual(Array.from(view.templates(), template => Array.from(template.parameters)), [
        ["{{Email}}", "{{ConfirmationLink}}"],
        ["{{Email}}", "{{ResetCode}}"],
        ["{{Email}}", "{{ResetLink}}"],
        ["{{Email}}", "{{MagicLink}}"],
        ["{{RemoteIp}}", "{{UserAgent}}"],
        []
    ]);
});

test("rich editor loads silently and writes only when edited", () => {
    const handlers = {};
    let html = "";
    let editor;
    const root = { querySelector: () => null, querySelectorAll: () => [] };
    function Quill() {
        editor = this;
        this.root = root;
        this.clipboard = { convert: ({ html: source }) => source.replace(/<table[^>]*>.*<\/table>/, "<p>converted</p>") };
        this.getModule = () => ({ container: { querySelectorAll: () => [] } });
        this.getText = () => html ? "content" : "";
        this.getSemanticHTML = () => html;
        this.setContents = (value, source) => { assert.equal(source, "silent"); html = value; };
        this.enable = () => {};
        this.on = (event, handler) => { handlers[event] = handler; };
    }
    const plugins = { register() {}, attach() {} };
    vm.runInNewContext(fs.readFileSync(path.join(core, "bindings/richeditor.js"), "utf8"), {
        define(names, factory) { factory(ko, Quill, { t: key => key }, plugins, plugins); }
    });
    const { view } = setup();
    const template = view.templates()[0];
    const original = template.value();
    const element = {};
    const options = () => ({ value: template.richValue, enabled: true, linkTargets: false });
    ko.bindingHandlers.richEditor.init(element, options);
    ko.bindingHandlers.richEditor.update(element, options);
    assert.equal(template.value(), original);
    assert.equal(view.request().smtp.templates.Confirmation, original);
    html = "<p>Edited {{Link}}</p>";
    handlers["text-change"]();
    assert.equal(template.value(), "<p>Edited {{Link}}</p>");
    assert.equal(editor.root, root);
});

test("the visual editor receives accessible labels after rendering", () => {
    const { view } = setup();
    const attributes = {};
    const root = { setAttribute: (name, value) => { attributes[name] = value; } };
    view.templates()[0].editorMounted([{ nodeType: 1, querySelector: () => root }]);
    assert.equal(attributes.role, "textbox");
    assert.equal(attributes["aria-labelledby"], "email-template-0-label");
    assert.equal(attributes["aria-describedby"], "email-templates-help email-templates-wysiwyg-help email-template-0-parameters");
});

test("an older email settings response cannot replace a newer response", async () => {
    const pending = [];
    let Editor;
    vm.runInNewContext(fs.readFileSync(path.join(core, "viewmodels/emailsettings.js"), "utf8"), {
        define(names, factory) {
            Editor = factory(ko, { loadEmail: () => new Promise(resolve => pending.push(resolve)) }, { t: key => key });
        }, Promise
    });
    const view = new Editor(() => true);
    const data = server => ({
        providers: ["Smtp"], authenticationTypes: ["No"], provider: "Smtp",
        smtp: { server, port: 25, ssl: true, from: "", authentication: "No",
            username: "", passwordMask: "", templates: {} },
        defaultTemplates: {}
    });
    const first = view.load();
    const second = view.load();
    pending[1]({ ok: true, data: data("new") });
    await second;
    pending[0]({ ok: true, data: data("old") });
    await first;
    assert.equal(view.server(), "new");
    assert.equal(view.loaded(), true);
});
