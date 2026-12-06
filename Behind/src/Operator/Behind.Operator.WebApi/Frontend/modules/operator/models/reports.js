define(["models/http", "models/results", "models/i18n", "modules/operator/models/numbers"], function (http, results, i18n, numbers) {
    var outcome = results.create({});
    var failures = { 401: results.sessionExpired, 403: "operator.reports.denied", 404: "operator.reports.notFound" };
    function read(url) {
        return http.getJsonText(url).then(function (response) {
            var result = outcome.loaded(response, failures);
            if (result.ok) { result.data = numbers.parse(result.data); }
            return result;
        });
    }
    function list(page) {
        return read("/operator/reports?page=" + encodeURIComponent(page)).then(function (result) {
            if (!result.ok) { return result; }
            var data = result.data.reports;
            if (!data || !Array.isArray(data.items) || ["page", "pageCount", "pageSize", "total"].some(function (key) {
                var value = Number(data[key]);
                return !Number.isSafeInteger(value) || value < 0 || (key === "page" && value < 1);
            })) {
                return { ok: false, message: i18n.t("operator.reports.pageInvalid") };
            }
            ["page", "pageCount", "pageSize", "total"].forEach(function (key) { data[key] = Number(data[key]); });
            return result;
        });
    }
    function text(value) {
        return value === null || value === undefined ? i18n.t("operator.reports.unavailable") : String(value);
    }
    function json(value) {
        return value === null || value === undefined ? i18n.t("operator.reports.unavailable") : numbers.stringify(value);
    }
    function entries(value) {
        return value && typeof value === "object" && !Array.isArray(value) ? Object.keys(value).map(function (key) {
            return { name: key, value: json(value[key]) };
        }) : [];
    }
    function scopePath(scope) {
        return scope && scope.run && scope.run.scope && Array.isArray(scope.run.scope.invocationPath) ?
            scope.run.scope.invocationPath.map(String) : null;
    }
    function project(report) {
        var scopes = [report.root].concat(Array.isArray(report.children) ? report.children : []).filter(function (scope) {
            return scope && scope.run && scope.graph;
        });
        function trustedPath(scope) {
            if (scope === scopes[0]) { return []; }
            var path = scopePath(scope), root = scopes[0] && scopes[0].run.id;
            return path && path.length && root && root.key && scope.run.scope.rootRunId &&
                String(scope.run.scope.rootRunId) === String(root.key) ? path : null;
        }
        function samePath(left, right) { return left && right && left.length === right.length && left.every(function (id, index) { return id === right[index]; }); }
        function scoped(path) {
            if (path.length === 0) { return scopes[0]; }
            var matches = scopes.filter(function (scope) { return samePath(trustedPath(scope), path); });
            return matches.length === 1 ? matches[0] : null;
        }
        function named(graph, id) {
            var all = [].concat(graph.nodes || [], graph.reusedNodes || [], graph.subgraphs || [], graph.fixtures || []);
            var found = all.find(function (item) { return String(item.id) === String(id); });
            return found && found.name ? found.name + " (" + text(id) + ")" : text(id);
        }
        function pathLabel(path) {
            if (!path) { return i18n.t("operator.reports.unavailable"); }
            if (!path.length) { return i18n.t("operator.reports.root"); }
            return path.map(function (id, index) {
                var parent = scoped(path.slice(0, index));
                return parent ? named(parent.graph, id) : text(id);
            }).join(" / ");
        }
        function binding(scope, input) {
            if (!input || !input.kind) { return i18n.t("operator.reports.unavailable"); }
            var graph = scope.graph;
            if (input.kind === "literal") { return i18n.t("operator.reports.literal") + ": " + json(input.value); }
            if (input.kind === "fixture") { return i18n.t("operator.reports.fixture") + ": " + named(graph, input.fixtureId); }
            if (input.kind === "output") { return i18n.t("operator.reports.nodeOutput") + ": " + named(graph, input.nodeId) + " / " + text(input.port); }
            if (input.kind === "graphInput") { return i18n.t("operator.reports.graphInput") + ": " + text(input.port); }
            if (input.kind === "entity" && input.reference) {
                var relative = Array.isArray(input.reference.invocationPath) ? input.reference.invocationPath.map(String) : null;
                var base = trustedPath(scope);
                var path = base && relative ? base.concat(relative) : null;
                var target = path && scoped(path), entity = input.reference.entity || {};
                var id = entity.nodeId || entity.fixtureId;
                return i18n.t("operator.reports.entity") + ": " + pathLabel(path) + " / " + text(entity.kind) +
                    (id ? " / " + (target ? named(target.graph, id) : text(id)) : "") + (entity.port ? " / " + entity.port : "");
            }
            return json(input);
        }
        function connections(scope) {
            var graph = scope.graph, result = [];
            function add(target, input) { result.push({ target: target, source: binding(scope, input) }); }
            function inputs(item, category) {
                Object.keys(item.inputs || {}).forEach(function (key) { add(category + ": " + named(graph, item.id) + " / " + key, item.inputs[key]); });
            }
            (graph.nodes || []).forEach(function (item) { inputs(item, i18n.t("operator.reports.node")); });
            (graph.reusedNodes || []).forEach(function (item) { inputs(item, i18n.t("operator.reports.node")); });
            (graph.subgraphs || []).forEach(function (item) {
                inputs(item, i18n.t("operator.reports.invocation"));
                Object.keys(item.outputMappings || {}).forEach(function (alias) {
                    result.push({ target: named(graph, item.id) + " / " + alias,
                        source: i18n.t("operator.reports.childOutput") + ": " + text(item.outputMappings[alias]) });
                });
            });
            (graph.outputs || []).forEach(function (item) { add(i18n.t("operator.reports.graphOutput") + ": " + text(item.name), item.value); });
            if (graph.classification) {
                add(i18n.t("operator.reports.expected"), graph.classification.expected);
                add(i18n.t("operator.reports.observed"), graph.classification.observed);
            }
            return result;
        }
        return scopes.map(function (scope, index) {
            var run = scope.run, graph = scope.graph, path = trustedPath(scope);
            var classification = run.classification;
            return {
                label: text(graph.name) + " — " + pathLabel(path),
                path: pathLabel(path), pathIds: path, run: run, graph: graph,
                outcomes: (run.outcomes || []).map(function (item) {
                    return { name: named(graph, item.nodeId), stage: text(item.stage), status: text(item.status),
                        diagnostic: item.diagnosticCode !== null && item.diagnosticCode !== undefined ? text(item.diagnosticCode) :
                            (item.diagnostic ? json(item.diagnostic) : null), outputs: entries(item.outputs) };
                }),
                classification: classification ? {
                    complete: text(classification.isComplete), satisfied: text(classification.isSatisfied),
                    items: (classification.items || []).map(function (item) {
                        return { key: text(item.matchKey), status: text(item.status), reason: text(item.reason) };
                    }),
                    violations: (classification.violations || []).map(function (item) {
                        return { node: named(graph, item.ruleNodeId), key: text(item.matchKey), reason: text(item.reason) };
                    })
                } : null,
                connections: connections(scope),
                fixtures: (graph.fixtures || []).map(function (item) { return { name: named(graph, item.id), value: json(item.value) }; }),
                inputs: (graph.inputs || []).map(function (item) { return { name: text(item.name), type: text(item.type), required: text(item.required) }; }),
                runtimeInputsAvailable: !!run.inputs && typeof run.inputs === "object" && !Array.isArray(run.inputs),
                runtimeInputs: entries(run.inputs)
            };
        });
    }
    return { list: list, get: function (id) { return read("/operator/reports/" + encodeURIComponent(id)); }, project: project, text: text, json: json };
});
