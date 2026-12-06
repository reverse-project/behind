define(["ko", "text!modules/operator/operator-graph-map-1.0.0.schema.json", "modules/operator/models/numbers"], function (ko, schemaText, numbers) {
    var schema = JSON.parse(schemaText);
    var has = function (object, key) { return Object.prototype.hasOwnProperty.call(object, key); };

    function uuid() {
        var bytes = new Uint8Array(16);
        window.crypto.getRandomValues(bytes);
        bytes[6] = (bytes[6] & 15) | 64;
        bytes[8] = (bytes[8] & 63) | 128;
        var hex = Array.from(bytes, function (byte) { return byte.toString(16).padStart(2, "0"); }).join("");
        return hex.slice(0, 8) + "-" + hex.slice(8, 12) + "-" + hex.slice(12, 16) + "-" +
            hex.slice(16, 20) + "-" + hex.slice(20);
    }

    function resolve(spec) {
        if (!spec.$ref) {
            return spec;
        }
        var prefix = "#/$defs/";
        if (!spec.$ref.startsWith(prefix) || !schema.$defs[spec.$ref.slice(prefix.length)]) {
            throw new Error("Unsupported graph schema reference: " + spec.$ref);
        }
        return schema.$defs[spec.$ref.slice(prefix.length)];
    }

    function defaultValue(spec, name) {
        spec = resolve(spec);
        if (spec.oneOf) {
            var nullable = spec.oneOf.find(function (item) { return resolve(item).type === "null"; });
            return nullable ? null : defaultValue(spec.oneOf[0], name);
        }
        if (has(spec, "const")) {
            return spec.const;
        }
        if (spec.enum) {
            return spec.enum[0];
        }
        if (spec.type === "object") {
            var result = {};
            (spec.required || []).forEach(function (key) {
                result[key] = defaultValue(spec.properties[key], key);
            });
            return result;
        }
        if (spec.type === "array") {
            return [];
        }
        if (spec.type === "boolean") {
            return false;
        }
        if (spec.type === "number" || spec.type === "integer") {
            return 0;
        }
        if (spec.type === "null") {
            return null;
        }
        return name === "id" ? uuid() : "";
    }

    function variantKey(spec, index) {
        spec = resolve(spec);
        var discriminator = spec.properties && spec.properties.kind;
        if (discriminator) {
            return discriminator.const || (discriminator.enum && discriminator.enum.join(","));
        }
        if (spec.enum) {
            return "policy";
        }
        return spec.type === "null" ? "none" : spec.type || String(index);
    }

    function matches(spec, value) {
        spec = resolve(spec);
        if (spec.type === "null") {
            return value === null;
        }
        if (spec.enum) {
            return spec.enum.includes(value);
        }
        if (spec.type === "object") {
            if (!value || typeof value !== "object" || Array.isArray(value)) {
                return false;
            }
            var discriminator = spec.properties && spec.properties.kind;
            return !discriminator || (has(discriminator, "const")
                ? value.kind === discriminator.const : discriminator.enum.includes(value.kind));
        }
        return typeof value === spec.type;
    }

    function field(name, source, value, options) {
        var spec = resolve(source);
        var node = { name: name, source: source, type: "", readOnly: !!(options && options.readOnly) };
        node.mapKey = ko.observable(name);
        node.isMapEntry = !!(options && options.mapEntry);

        if (spec.oneOf) {
            node.type = "choice";
            node.variants = spec.oneOf.map(function (item, index) {
                return { key: variantKey(item, index), index: index };
            });
            var selected = spec.oneOf.findIndex(function (item) { return matches(item, value); });
            if (selected < 0) {
                throw new Error("Graph value does not match the schema at " + name);
            }
            node.selected = ko.observable(selected);
            node.content = ko.observable(field(name, spec.oneOf[selected], value, options));
            node.selected.subscribe(function (index) {
                node.content(field(name, spec.oneOf[index], defaultValue(spec.oneOf[index], name), options));
            });
            node.read = function () { return node.content().read(); };
            return node;
        }
        if (spec.type === "object") {
            node.type = "object";
            node.children = ko.observableArray([]);
            Object.keys(value).forEach(function (key) {
                var childSpec = spec.properties && has(spec.properties, key)
                    ? spec.properties[key] : spec.additionalProperties;
                if (!childSpec || typeof childSpec !== "object") {
                    throw new Error("Unexpected graph property: " + key);
                }
                node.children.push(field(key, childSpec, value[key], {
                    mapEntry: !(spec.properties && has(spec.properties, key)),
                    readOnly: node.readOnly || (name === "graph" && key === "id")
                }));
            });
            node.canAdd = !!spec.additionalProperties && typeof spec.additionalProperties === "object";
            node.add = function () {
                node.children.push(field("", spec.additionalProperties, defaultValue(spec.additionalProperties, ""), { mapEntry: true }));
            };
            node.remove = function (child) { node.children.remove(child); };
            node.read = function () {
                var result = {};
                node.children().forEach(function (child) {
                    var key = child.isMapEntry ? child.mapKey() : child.name;
                    if (!key.trim() || has(result, key)) {
                        throw new Error("invalid-map-key");
                    }
                    Object.defineProperty(result, key, { value: child.read(), enumerable: true, writable: true, configurable: true });
                });
                return result;
            };
            return node;
        }
        if (spec.type === "array") {
            node.type = "array";
            node.children = ko.observableArray(value.map(function (item) { return field("", spec.items, item); }));
            node.canAdd = !["nodes", "fixtures", "inputs", "outputs", "triggers", "subgraphs"].includes(name);
            node.add = function () { node.append(defaultValue(spec.items, "")); };
            node.append = function (item) { node.children.push(field("", spec.items, item)); };
            node.remove = function (child) { node.children.remove(child); };
            node.read = function () { return node.children().map(function (child) { return child.read(); }); };
            return node;
        }
        if (spec.type === "null") {
            node.type = "null";
            node.read = function () { return null; };
            return node;
        }
        node.type = spec.enum ? "enum" : has(spec, "const") ? "constant" : spec.type;
        node.options = spec.enum || [];
        node.value = ko.observable(numbers.isRaw(value) ? value.text : value);
        node.read = function () {
            var current = node.value();
            if (node.type === "number" || node.type === "integer") {
                var text = String(current);
                if (node.type === "integer" && !/^-?(?:0|[1-9]\d*)$/.test(text)) {
                    throw new Error("invalid-number");
                }
                return numbers.raw(text);
            }
            return current;
        };
        return node;
    }

    function child(node, name) {
        return node.children().find(function (item) { return item.name === name; });
    }

    function newGraph() {
        return {
            id: { key: uuid(), version: 1 }, name: "", nodes: [], dependencies: [], fixtures: [],
            triggers: [], errorPolicy: "stop", classification: null, inputs: [], outputs: [],
            subgraphs: [], layout: {}
        };
    }

    return {
        create: function (graph) { return field("graph", { $ref: "#/$defs/graph" }, graph); },
        child: child,
        setInput: function (node, name, value) {
            var inputs = child(node, "inputs");
            var index = inputs.children().findIndex(function (item) { return item.mapKey() === name; });
            var replacement = field(name, resolve(inputs.source).additionalProperties, value, { mapEntry: true });
            if (index < 0) {
                inputs.children.push(replacement);
            } else {
                inputs.children.splice(index, 1, replacement);
            }
        },
        setField: function (node, name, value) {
            var old = child(node, name);
            var replacement = field(name, old.source, value, { readOnly: old.readOnly });
            node.children.splice(node.children.indexOf(old), 1, replacement);
        },
        setPosition: function (graph, key, position) {
            var layout = child(graph, "layout");
            if (!layout) {
                var graphSpec = resolve(graph.source);
                layout = field("layout", graphSpec.properties.layout, {});
                graph.children.push(layout);
            }
            var entry = layout.children().find(function (item) { return item.mapKey() === key; });
            if (entry) {
                child(entry, "x").value(String(position.x));
                child(entry, "y").value(String(position.y));
            } else {
                layout.children.push(field(key, resolve(layout.source).additionalProperties, position, { mapEntry: true }));
            }
        },
        renamePosition: function (graph, from, to) {
            var layout = child(graph, "layout");
            if (!layout || layout.children().some(function (entry) { return entry.mapKey() === to; })) { return; }
            var entry = layout.children().find(function (item) { return item.mapKey() === from; });
            if (entry) { entry.mapKey(to); }
        },
        removePosition: function (graph, key) {
            var layout = child(graph, "layout");
            var entry = layout && layout.children().find(function (item) { return item.mapKey() === key; });
            if (entry) { layout.remove(entry); }
        },
        nodeEditor: function (node, capability) {
            var inputs = child(node, "inputs");
            var choices = {
                "operator.http.request": { method: ["GET", "HEAD", "POST", "PUT", "PATCH", "DELETE"] },
                "operator.generator.random-text": {
                    alphabet: ["alphanumeric", "letters", "lowercase", "uppercase", "digits", "hex", "custom"]
                },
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
            function literal(type) {
                if (type === "textList" || type === "list") { return { kind: type, values: [] }; }
                if (type === "object") { return { kind: type, values: {} }; }
                if (type === "secret") { return { kind: type, provider: "", key: "" }; }
                if (type === "number") { return { kind: type, value: numbers.raw("0") }; }
                if (type === "boolean") { return { kind: type, value: false }; }
                return { kind: type, value: "" };
            }
            return {
                ports: capability.inputs.map(function (port) {
                    var binding = ko.pureComputed(function () {
                        return inputs.children().find(function (entry) { return entry.mapKey() === port.name; });
                    });
                    return {
                        port: port,
                        choices: (choices[capability.key] || choices[capability.key.replace(/\.execution$/, "")] || {})[port.name] || [],
                        binding: binding,
                        literal: ko.pureComputed(function () {
                            var entry = binding();
                            return entry && entry.selected() === 0 ? child(entry.content(), "value").content() : null;
                        }),
                        textValue: ko.pureComputed(function () {
                            var entry = binding();
                            if (!entry || entry.selected() !== 0) { return null; }
                            var value = child(entry.content(), "value").content();
                            return child(value, "kind").value() === "text" ? child(value, "value").value : null;
                        }),
                        addLiteral: function () {
                            var value = literal(port.type);
                            var replacement = field(port.name, resolve(inputs.source).additionalProperties,
                                { kind: "literal", value: value }, { mapEntry: true });
                            inputs.children.push(replacement);
                        },
                        remove: function () {
                            var entry = binding();
                            if (entry) { inputs.remove(entry); }
                        }
                    };
                })
            };
        },
        executionInputs: function (ports) {
            var capability = { key: "operator.manual", version: "1.0.0", inputs: ports };
            var node = field("node", resolve(schema.$defs.graph).properties.nodes.items, this.newNode(uuid()));
            return {
                editor: this.nodeEditor(node, capability),
                read: function () {
                    return Object.fromEntries(Object.entries(node.read().inputs).map(function (entry) {
                        return [entry[0], entry[1].value];
                    }));
                }
            };
        },
        newGraph: newGraph,
        newNode: function (entityId) {
            return { id: uuid(), entityId: entityId, inputs: {}, errorPolicy: null };
        },
        uuid: uuid,
        newInvocation: function (graph) {
            return { id: uuid(), name: graph.name, childGraphId: graph.id, inputs: {},
                outputMappings: Object.fromEntries(graph.outputs.map(function (output) { return [output.name, output.name]; })),
                errorPolicy: null };
        }
    };
});
