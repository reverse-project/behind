define(["ko", "quill", "models/i18n", "modules/fansub/models/wiki"], function (ko, Quill, i18n, wiki) {
    var Embed = Quill.import("blots/embed");
    var Delta = Quill.import("delta");
    var prefix = "fansub-wiki-delta-v1:";
    var formats = ["header", "bold", "italic", "underline", "strike", "list",
        "blockquote", "code-block", "fansubWikiLink", "fansubWikiCarriageReturn"];
    var toolbar = [
        [{ header: [1, 2, 3, false] }],
        ["bold", "italic", "underline", "strike"],
        [{ list: "ordered" }, { list: "bullet" }],
        ["blockquote", "code-block", "clean"]
    ];
    var labels = [
        [".ql-header", "richeditor.heading"],
        ["button.ql-bold", "richeditor.bold"],
        ["button.ql-italic", "richeditor.italic"],
        ["button.ql-underline", "richeditor.underline"],
        ["button.ql-strike", "richeditor.strike"],
        ['button.ql-list[value="ordered"]', "richeditor.orderedList"],
        ['button.ql-list[value="bullet"]', "richeditor.bulletList"],
        ["button.ql-blockquote", "richeditor.blockquote"],
        ["button.ql-code-block", "richeditor.codeBlock"],
        ["button.ql-clean", "richeditor.clean"]
    ];

    function linkPart(value) {
        var parts = wiki.parts(value);
        return parts.length === 1 && parts[0].token === value ? parts[0] : null;
    }

    class WikiLink extends Embed {
        static create(value) {
            var node = super.create();
            var part = linkPart(value);
            if (!part) {
                throw new Error("Invalid wiki link");
            }
            node.setAttribute("data-wiki-token", value);
            node.setAttribute("href", "#/fansub/wiki/" + encodeURIComponent(part.id));
            node.textContent = part.text.trim() ? part.text : i18n.t("fansub.wiki.untitledLink");
            return node;
        }

        static value(node) {
            return node.getAttribute("data-wiki-token");
        }
    }

    WikiLink.blotName = "fansubWikiLink";
    WikiLink.tagName = "a";
    WikiLink.className = "fansub-wiki-link";
    Quill.register(WikiLink);

    class CarriageReturn extends Embed {
        static create() {
            var node = super.create();
            node.setAttribute("aria-hidden", "true");
            return node;
        }

        static value() {
            return true;
        }
    }

    CarriageReturn.blotName = "fansubWikiCarriageReturn";
    CarriageReturn.tagName = "span";
    CarriageReturn.className = "fansub-wiki-carriage-return";
    Quill.register(CarriageReturn);

    function contents(body) {
        if (body.indexOf(prefix) === 0) {
            var parsed = JSON.parse(body.slice(prefix.length));
            if (!parsed || !Array.isArray(parsed.ops) || Object.keys(parsed).some(function (key) { return key !== "ops"; })
                || !parsed.ops.length) {
                throw new Error("Invalid wiki document");
            }
            parsed.ops.forEach(function (op) {
                if (!op || Object.keys(op).some(function (key) { return key !== "insert" && key !== "attributes"; })) {
                    throw new Error("Invalid wiki operation");
                }
                if (typeof op.insert !== "string") {
                    var value = op.insert;
                    if (!value || typeof value !== "object" || Array.isArray(value) || Object.keys(value).length !== 1
                        || !(typeof value.fansubWikiLink === "string" && linkPart(value.fansubWikiLink))
                            && value.fansubWikiCarriageReturn !== true) {
                        throw new Error("Invalid wiki embed");
                    }
                }
                if (op.attributes !== undefined) {
                    if (!op.attributes || typeof op.attributes !== "object" || Array.isArray(op.attributes)) {
                        throw new Error("Invalid wiki formatting");
                    }
                    Object.keys(op.attributes).forEach(function (key) {
                        var value = op.attributes[key];
                        var valid = ["bold", "italic", "underline", "strike", "blockquote"].indexOf(key) >= 0
                            ? value === true
                            : key === "code-block" ? value === true || typeof value === "string" && value.length > 0
                                : key === "header" ? [1, 2, 3, 4, 5, 6].indexOf(value) >= 0
                                    : key === "list" && ["ordered", "bullet", "checked", "unchecked"].indexOf(value) >= 0;
                        if (!valid) {
                            throw new Error("Invalid wiki formatting");
                        }
                    });
                }
            });
            var last = parsed.ops[parsed.ops.length - 1].insert;
            if (typeof last !== "string" || !last.endsWith("\n")) {
                throw new Error("Invalid wiki document ending");
            }
            return parsed;
        }
        var delta = new Delta();
        wiki.parts(body).forEach(function (part) {
            if (part.token) {
                delta.insert({ fansubWikiLink: part.token });
            } else {
                part.text.split("\r").forEach(function (text, index) {
                    if (index) {
                        delta.insert({ fansubWikiCarriageReturn: true });
                    }
                    if (text) {
                        delta.insert(text);
                    }
                });
            }
        });
        return delta.insert("\n");
    }

    function read(quill) {
        var ops = quill.getContents().ops;
        if (ops.length === 1 && ops[0].insert === "\n" && !ops[0].attributes) {
            return "";
        }
        var body = prefix + JSON.stringify({ ops: ops });
        contents(body);
        return body;
    }

    ko.bindingHandlers.fansubWikiBody = {
        init: function (element, valueAccessor) {
            var options = valueAccessor();
            var quill = new Quill(element, {
                theme: "snow",
                formats: formats,
                modules: { toolbar: toolbar, uploader: { mimetypes: [] } }
            });
            quill.clipboard.addMatcher("a.fansub-wiki-link", function (node) {
                var value = node.getAttribute("data-wiki-token") || "";
                return linkPart(value)
                    ? new Delta().insert({ fansubWikiLink: value })
                    : new Delta().insert(node.textContent || "");
            });
            var toolbarElement = quill.getModule("toolbar").container;
            toolbarElement.classList.add("fansub-wiki-toolbar");
            var localizedLabels = ko.computed(function () {
                labels.forEach(function (entry) {
                    var label = i18n.t(entry[1]);
                    Array.prototype.forEach.call(toolbarElement.querySelectorAll(entry[0]), function (control) {
                        control.setAttribute("title", label);
                        control.setAttribute("aria-label", label);
                    });
                });
            });
            ko.utils.domNodeDisposal.addDisposeCallback(element, function () { localizedLabels.dispose(); });
            var writing = false;
            var selection = null;
            quill.root.setAttribute("role", "textbox");
            quill.root.setAttribute("aria-multiline", "true");
            quill.root.setAttribute("aria-labelledby", "fansub-wiki-body-label");
            quill.on("selection-change", function (range) {
                if (range) {
                    selection = range;
                }
            });
            quill.on("text-change", function () {
                writing = true;
                options.value(read(quill));
                writing = false;
            });
            ko.utils.domData.set(element, "fansubWikiBody", {
                quill: quill,
                isWriting: function () { return writing; },
                resetSelection: function () { selection = null; },
                insert: function (page) {
                    var range = quill.getSelection() || selection || { index: quill.getLength() - 1, length: 0 };
                    var index = Math.min(range.index, quill.getLength() - 1);
                    var length = Math.min(range.length, quill.getLength() - 1 - index);
                    var inCodeBlock = quill.getLines(index, Math.max(length, 1)).some(function (line) {
                        return !!quill.getFormat(quill.getIndex(line), 1)["code-block"];
                    });
                    if (inCodeBlock) {
                        return false;
                    }
                    quill.updateContents(new Delta().retain(index).delete(length)
                        .insert({ fansubWikiLink: wiki.link(page) }), "user");
                    quill.setSelection(index + 1, 0, "silent");
                    quill.focus();
                    return true;
                }
            });
        },
        update: function (element, valueAccessor) {
            var options = valueAccessor();
            var editor = ko.utils.domData.get(element, "fansubWikiBody");
            var value = ko.unwrap(options.value) || "";
            var documentContents;
            try {
                documentContents = contents(value);
                options.invalid(false);
            } catch (error) {
                options.invalid(true);
            }
            var enabled = ko.unwrap(options.enabled) !== false && !!documentContents;
            editor.quill.enable(enabled);
            var toolbarElement = editor.quill.getModule("toolbar").container;
            toolbarElement.setAttribute("aria-disabled", String(!enabled));
            Array.prototype.forEach.call(toolbarElement.querySelectorAll("button, select"),
                function (control) { control.disabled = !enabled; });
            Array.prototype.forEach.call(toolbarElement.querySelectorAll(".ql-picker-label"), function (control) {
                control.setAttribute("aria-disabled", String(!enabled));
                control.setAttribute("tabindex", enabled ? "0" : "-1");
            });
            if (!documentContents) {
                editor.quill.setContents(new Delta().insert("\n"), "silent");
            } else if (!editor.isWriting() && value !== read(editor.quill)) {
                editor.resetSelection();
                editor.quill.setContents(documentContents, "silent");
            }
        }
    };

    ko.bindingHandlers.fansubWikiDisplay = {
        init: function (element) {
            var quill = new Quill(element, {
                readOnly: true,
                theme: "snow",
                formats: formats,
                modules: { toolbar: false }
            });
            ko.utils.domData.set(element, "fansubWikiDisplay", quill);
        },
        update: function (element, valueAccessor) {
            var quill = ko.utils.domData.get(element, "fansubWikiDisplay");
            try {
                quill.setContents(contents(ko.unwrap(valueAccessor()) || ""), "silent");
                quill.root.removeAttribute("role");
            } catch (error) {
                quill.setText(i18n.t("fansub.wiki.invalidBody"), "silent");
                quill.root.setAttribute("role", "alert");
            }
        }
    };

    return {
        insert: function (element, page) {
            return ko.utils.domData.get(element, "fansubWikiBody").insert(page);
        }
    };
});
