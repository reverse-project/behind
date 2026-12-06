define(["ko", "models/i18n", "modules/operator/models/numbers"], function (ko, i18n, numbers) {
    function dictionary(value) { return value && typeof value === "object" && !Array.isArray(value); }
    function canonical(value) {
        if (numbers.isRaw(value) || value === null || typeof value !== "object") { return numbers.stringify(value); }
        if (Array.isArray(value)) { return "[" + value.map(canonical).join(",") + "]"; }
        return "{" + Object.keys(value).sort().map(function (key) { return JSON.stringify(key) + ":" + canonical(value[key]); }).join(",") + "}";
    }
    function build(scopes, selected) {
        var nodes = [], edges = [], maps = [], pathMap = new Map(), prefix = selected.pathIds;
        var included = scopes.filter(function (scope) {
            if (scope === selected) { return true; }
            if (prefix && !prefix.length && !scope.pathIds) { return true; }
            return prefix && scope.pathIds && scope.pathIds.length > prefix.length &&
                prefix.every(function (id, index) { return scope.pathIds[index] === id; });
        });
        function add(label, type, value, status, scope) {
            var item = { key: "n" + nodes.length, label: String(label), type: type, value: value,
                display: value === undefined ? i18n.t("operator.reports.unavailable") : numbers.stringify(value),
                status: status || "", scope: scope.path, stage: null, diagnostic: null,
                inputsAvailable: null, outputsAvailable: null };
            nodes.push(item);
            return item;
        }
        function edge(source, target, kind, label) {
            if (source && target) { edges.push({ key: "e" + edges.length, source: source, target: target, kind: kind, label: label }); }
        }
        function nested(parent, value, scope) {
            if (!value || typeof value !== "object" || numbers.isRaw(value)) { return; }
            var values = value.values;
            if (!Array.isArray(values) && !dictionary(values)) { return; }
            Object.keys(values).forEach(function (key) {
                var childValue = values[key], type = childValue && typeof childValue === "object" && childValue.kind ?
                    childValue.kind : (value.kind === "textList" ? "text" : typeof childValue);
                var child = add(key, type, childValue, "", scope);
                edge(parent, child, "structure", i18n.t("operator.reports.contains"));
                nested(child, childValue, scope);
            });
        }
        function values(parent, dict, prefixLabel, scope) {
            var result = Object.create(null);
            if (!dictionary(dict)) { return result; }
            Object.keys(dict).forEach(function (name) {
                var value = dict[name], type = value && value.kind ? value.kind : i18n.t("operator.reports.unavailable");
                var item = add(prefixLabel + ": " + name, type, value, "", scope);
                result[name] = item;
                edge(parent, item, "structure", i18n.t("operator.reports.contains"));
                nested(item, value, scope);
            });
            return result;
        }
        included.forEach(function (scope) {
            var run = scope.run, scopeNode = add(scope.label, i18n.t("operator.reports.scope"), undefined, run.status, scope);
            scopeNode.inputsAvailable = dictionary(run.inputs);
            scopeNode.outputsAvailable = dictionary(run.outputs);
            var map = { scope: scope, root: scopeNode, inputs: values(scopeNode, run.inputs, i18n.t("operator.reports.runtimeInput"), scope),
                outputs: values(scopeNode, run.outputs, i18n.t("operator.reports.runtimeOutput"), scope), outcomes: Object.create(null) };
            (run.outcomes || []).forEach(function (outcome) {
                var definition = [].concat(scope.graph.nodes || [], scope.graph.reusedNodes || []).find(function (node) { return String(node.id) === String(outcome.nodeId); });
                var label = definition && definition.name ? definition.name + " (" + outcome.nodeId + ")" : String(outcome.nodeId);
                var node = add(label, i18n.t("operator.reports.node"), undefined, outcome.status, scope);
                node.stage = outcome.stage;
                node.diagnostic = outcome.diagnosticCode;
                node.inputsAvailable = dictionary(outcome.inputs);
                node.outputsAvailable = dictionary(outcome.outputs);
                edge(scopeNode, node, "structure", i18n.t("operator.reports.contains"));
                var key = String(outcome.nodeId);
                if (Object.prototype.hasOwnProperty.call(map.outcomes, key)) {
                    map.outcomes[key] = null;
                } else {
                    map.outcomes[key] = { root: node, inputs: values(node, outcome.inputs, i18n.t("operator.reports.runtimeInput"), scope),
                        outputs: values(node, outcome.outputs, i18n.t("operator.reports.runtimeOutput"), scope) };
                }
            });
            maps.push(map);
            if (scope.pathIds) {
                var pathKey = JSON.stringify(scope.pathIds), existing = pathMap.get(pathKey);
                pathMap.set(pathKey, existing === undefined ? map : null);
            }
        });
        function child(map, id) {
            if (!map.scope.pathIds) { return null; }
            return pathMap.get(JSON.stringify(map.scope.pathIds.concat(String(id)))) || null;
        }
        function source(map, input) {
            if (!input) { return null; }
            if (input.kind === "graphInput") { return map.inputs[input.port]; }
            if (input.kind === "output") {
                var outcome = map.outcomes[String(input.nodeId)];
                if (outcome) { return outcome.outputs[input.port]; }
                var invocation = (map.scope.graph.subgraphs || []).find(function (item) { return String(item.id) === String(input.nodeId); });
                var sub = invocation && child(map, invocation.id);
                return sub && invocation.outputMappings && sub.outputs[invocation.outputMappings[input.port]];
            }
            if (input.kind === "entity" && input.reference && Array.isArray(input.reference.invocationPath) && map.scope.pathIds) {
                var path = map.scope.pathIds.concat(input.reference.invocationPath.map(String));
                var target = pathMap.get(JSON.stringify(path)), entity = input.reference.entity || {};
                if (!target) { return null; }
                if (entity.kind === "graphInput") { return target.inputs[entity.port]; }
                if (entity.kind === "graphOutput") { return target.outputs[entity.port]; }
                if (entity.kind === "nodeOutput" || entity.kind === "nodeInput") {
                    var targetOutcome = target.outcomes[String(entity.nodeId)];
                    return targetOutcome && (entity.kind === "nodeOutput" ? targetOutcome.outputs[entity.port] : targetOutcome.inputs[entity.port]);
                }
            }
            return null;
        }
        function bind(map, input, target) {
            var from = source(map, input);
            if (from && target && canonical(from.value) === canonical(target.value)) {
                edge(from, target, "captured", i18n.t("operator.reports.capturedConnection"));
            }
        }
        maps.forEach(function (map) {
            if (map.scope.pathIds && map.scope.pathIds.length) {
                var parent = pathMap.get(JSON.stringify(map.scope.pathIds.slice(0, -1)));
                var id = map.scope.pathIds[map.scope.pathIds.length - 1];
                if (parent && (parent.scope.graph.subgraphs || []).some(function (item) { return String(item.id) === id; })) {
                    edge(parent.root, map.root, "scope", i18n.t("operator.reports.invocation"));
                }
            }
            [].concat(map.scope.graph.nodes || [], map.scope.graph.reusedNodes || []).forEach(function (definition) {
                var outcome = map.outcomes[String(definition.id)];
                if (!outcome) { return; }
                Object.keys(definition.inputs || {}).forEach(function (port) { bind(map, definition.inputs[port], outcome.inputs[port]); });
            });
            (map.scope.graph.subgraphs || []).forEach(function (invocation) {
                var sub = child(map, invocation.id);
                if (!sub) { return; }
                Object.keys(invocation.inputs || {}).forEach(function (port) { bind(map, invocation.inputs[port], sub.inputs[port]); });
            });
            (map.scope.graph.outputs || []).forEach(function (output) { bind(map, output.value, map.outputs[output.name]); });
        });
        return { nodes: nodes, edges: edges };
    }
    function Explorer() {
        var self = this;
        self.graph = ko.observable({ nodes: [], edges: [] });
        self.query = ko.observable("");
        self.selected = ko.observable(null);
        self.selectedEdge = ko.observable(null);
        self.connectedOnly = ko.observable(false);
        self.viewport = ko.observable({ x: -30, y: -30, width: 1000, height: 600 });
        self.matches = ko.pureComputed(function () {
            var query = self.query().trim().toLocaleLowerCase();
            return self.graph().nodes.filter(function (node) {
                return !query || [node.label, node.type, node.status, node.scope, node.display].some(function (value) {
                    return String(value || "").toLocaleLowerCase().includes(query);
                });
            });
        });
        self.connections = ko.pureComputed(function () {
            var node = self.selected();
            return node ? self.graph().edges.filter(function (item) { return item.source === node || item.target === node; }) : [];
        });
        self.scene = ko.pureComputed(function () {
            var keys = new Set(self.matches().map(function (node) { return node.key; })), selected = self.selected();
            if (selected) { keys.add(selected.key); }
            if (selected && self.connectedOnly()) {
                keys = new Set([selected.key]);
                self.connections().forEach(function (item) { keys.add(item.source.key); keys.add(item.target.key); });
            }
            var visible = self.graph().nodes.filter(function (node) { return keys.has(node.key); });
            var columns = Math.ceil(Math.sqrt(visible.length || 1)), positions = new Map();
            var positioned = visible.map(function (node, index) {
                var item = { node: node, x: index % columns * 260, y: Math.floor(index / columns) * 110, selected: node === selected };
                positions.set(node.key, item);
                return item;
            });
            return { nodes: positioned, edges: self.graph().edges.filter(function (item) {
                return positions.has(item.source.key) && positions.has(item.target.key);
            }).map(function (item) { return { edge: item, source: positions.get(item.source.key), target: positions.get(item.target.key) }; }) };
        });
        self.fit = function () {
            var nodes = self.scene().nodes;
            self.viewport({ x: -30, y: -30, width: Math.max(260, nodes.reduce(function (max, item) { return Math.max(max, item.x + 240); }, 0)) + 60,
                height: Math.max(110, nodes.reduce(function (max, item) { return Math.max(max, item.y + 80); }, 0)) + 60 });
        };
        self.zoom = function (factor) {
            var view = self.viewport(), width = view.width * factor, height = view.height * factor;
            if (!Number.isFinite(width) || !Number.isFinite(height) || width <= 0 || height <= 0) { return; }
            self.viewport({ x: view.x + (view.width - width) / 2, y: view.y + (view.height - height) / 2, width: width, height: height });
        };
        self.zoomIn = function () { self.zoom(0.8); };
        self.zoomOut = function () { self.zoom(1.25); };
        self.select = function (node) { self.selected(node); self.selectedEdge(null); };
        self.selectEdge = function (item) { self.selectedEdge(item); };
        self.load = function (scopes, scope) {
            self.clear();
            if (scope) { self.graph(build(scopes, scope)); self.fit(); }
        };
        self.clear = function () {
            self.graph({ nodes: [], edges: [] }); self.selected(null); self.selectedEdge(null);
            self.query(""); self.connectedOnly(false); self.viewport({ x: -30, y: -30, width: 1000, height: 600 });
        };
        var filters = [self.query, self.connectedOnly].map(function (filter) { return filter.subscribe(self.fit); });
        self.dispose = function () {
            self.clear(); filters.forEach(function (item) { item.dispose(); });
            [self.matches, self.connections, self.scene].forEach(function (item) { item.dispose(); });
        };
    }
    return { build: build, Explorer: Explorer };
});
