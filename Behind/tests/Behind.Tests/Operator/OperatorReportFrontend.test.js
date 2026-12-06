const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const core = process.argv[2], operator = process.argv[3];
const ko = require(path.join(core, "libraries/knockout.min.js"));
function load(file, dependencies) {
    let result;
    vm.runInNewContext(fs.readFileSync(file, "utf8"), {
        define: (names, factory) => {
            if (typeof names === "function") { factory = names; names = []; }
            result = factory(...names.map(name => dependencies[name]));
        },
        Promise, JSON, Object, Array, Number, Symbol, BigInt
    }, { filename: file });
    return result;
}
function deferred() {
    let resolve;
    const promise = new Promise(done => { resolve = done; });
    return { promise, resolve };
}
async function tick() { await new Promise(resolve => setImmediate(resolve)); }
async function main() {
    const numbers = load(path.join(operator, "models/numbers.js"), {});
    const i18n = { t: key => key, tOr: key => key };
    const results = load(path.join(core, "models/results.js"), { "models/i18n": i18n });
    let url, response = '{"reports":{"total":1,"page":1,"pageCount":1,"pageSize":10,"items":[{"id":"run","version":9007199254740993}]}}';
    const http = { getJsonText: value => { url = value; return Promise.resolve({ ok: true, data: response }); } };
    const api = load(path.join(operator, "models/reports.js"), { "models/http": http, "models/results": results,
        "models/i18n": i18n, "modules/operator/models/numbers": numbers });
    const page = await api.list(1);
    assert.equal(url, "/operator/reports?page=1");
    assert.equal(String(page.data.reports.items[0].version), "9007199254740993");
    response = '{"reports":{"total":9007199254740993,"page":1,"pageCount":1,"pageSize":10,"items":[]}}';
    assert.equal((await api.list(1)).ok, false);
    response = '{"root":{}}';
    await api.get("a/b");
    assert.equal(url, "/operator/reports/a%2Fb");

    const graph = { name: "<root>", nodes: [{ id: "n", name: "Named node", inputs: {
        fromFixture: { kind: "fixture", fixtureId: "f" }, fromInput: { kind: "graphInput", port: "input" },
        fromChild: { kind: "entity", reference: { invocationPath: ["b"], entity: { kind: "nodeOutput", nodeId: "c", port: "out" } } }
    } }], subgraphs: [{ id: "a", name: "First", inputs: {}, outputMappings: { alias: "result" } },
        { id: "b", name: "Second", inputs: {}, outputMappings: {} }],
        fixtures: [{ id: "f", name: "Fixture", value: { kind: "text", value: "private" } }],
        inputs: [{ name: "input", type: "text", required: true }], outputs: [{ name: "result", value: { kind: "output", nodeId: "n", port: "out" } }] };
    const childGraph = { name: "Child", nodes: [{ id: "c", name: "Child node", inputs: {} }], subgraphs: [], fixtures: [], inputs: [], outputs: [] };
    const report = { root: { run: { id: { key: "root", version: 1 }, graphId: { key: "g", version: 2 },
        outcomes: [{ nodeId: "n", stage: "execution", status: "failed", diagnosticCode: "failed.code",
            outputs: { out: { kind: "number", value: numbers.raw("9007199254740993") } } }],
        classification: { isComplete: false, isSatisfied: false, items: [{ matchKey: "key", status: "missing", reason: "why" }],
            violations: [{ ruleNodeId: "n", matchKey: "key", reason: "rule" }] } }, graph },
        children: ["a", "b"].map((id, index) => ({ run: { id: { key: id, version: 1 }, outcomes: [],
            scope: { rootRunId: "root", invocationPath: [id] }, classification: null, inputs: index ? { foo: { kind: "text", value: "captured" } } : undefined }, graph: childGraph })) };
    const scopes = api.project(report);
    assert.equal(scopes.length, 3);
    assert.match(scopes[1].path, /First/);
    assert.match(scopes[2].path, /Second/);
    assert.match(scopes[0].connections.find(item => item.target.includes("fromChild")).source, /Second.*Child node/);
    assert.match(scopes[0].connections.find(item => item.target.includes("fromFixture")).source, /Fixture/);
    assert.match(scopes[0].connections.find(item => item.target.includes("alias")).source, /result/);
    assert.equal(scopes[0].outcomes[0].diagnostic, "failed.code");
    assert.match(scopes[0].outcomes[0].outputs[0].value, /9007199254740993/);
    assert.equal(scopes[0].classification.items[0].reason, "why");
    assert.match(scopes[0].classification.violations[0].node, /Named node/);
    assert.equal(scopes[0].runtimeInputsAvailable, false);
    assert.equal(scopes[2].runtimeInputsAvailable, true);
    assert.match(scopes[2].runtimeInputs[0].value, /captured/);
    const explorerModel = load(path.join(operator, "models/reportexplorer.js"), { ko, "models/i18n": i18n,
        "modules/operator/models/numbers": numbers });
    const nestedValue = { kind: "object", values: { list: { kind: "list", values: [
        { kind: "number", value: numbers.raw("9007199254740993") }, { kind: "text", value: "<unsafe>" }
    ] } } };
    graph.nodes.push({ id: "consumer", name: "Consumer", inputs: {
        linked: { kind: "output", nodeId: "n", port: "out" },
        fromChild: { kind: "entity", reference: { invocationPath: ["b"], entity: { kind: "nodeOutput", nodeId: "c", port: "out" } } },
        mismatch: { kind: "output", nodeId: "n", port: "out" },
        absent: { kind: "output", nodeId: "n", port: "out" },
        unrelated: { kind: "literal", value: nestedValue }
    } });
    report.root.run.outcomes[0].outputs.out = nestedValue;
    report.root.run.outcomes.push({ nodeId: "consumer", stage: "execution", status: "succeeded",
        inputs: { linked: nestedValue, fromChild: nestedValue, mismatch: { kind: "text", value: "different" }, unrelated: nestedValue }, outputs: null });
    report.root.run.outputs = { result: nestedValue };
    graph.subgraphs[0].inputs = { childInput: { kind: "output", nodeId: "n", port: "out" } };
    report.children[0].run.inputs = { childInput: nestedValue };
    report.children[1].run.inputs = { childInput: nestedValue };
    report.children[1].run.outcomes = [{ nodeId: "c", status: "succeeded", inputs: null, outputs: { out: nestedValue } }];
    const updated = api.project(report);
    const visual = explorerModel.build(updated, updated[0]);
    const captured = visual.edges.filter(edge => edge.kind === "captured");
    assert.equal(captured.length, 4);
    assert.ok(captured.some(edge => edge.target.label === "operator.reports.runtimeInput: linked"));
    assert.ok(captured.some(edge => edge.target.scope.includes("First") && edge.target.label.endsWith("childInput")));
    assert.ok(!captured.some(edge => edge.target.scope.includes("Second") && edge.target.label.endsWith("childInput")));
    assert.ok(captured.some(edge => edge.source.scope.includes("Second") && edge.target.label.endsWith("fromChild")));
    assert.ok(!captured.some(edge => /mismatch|absent|unrelated/.test(edge.target.label)));
    assert.equal(visual.edges.filter(edge => edge.kind === "scope").length, 2);
    assert.ok(visual.edges.some(edge => edge.kind === "structure" && edge.target.display.includes("<unsafe>")));
    assert.ok(visual.nodes.some(node => node.display.includes("9007199254740993")));
    const orphanReport = { root: report.root, children: [{ run: { id: { key: "orphan", version: 1 },
        scope: { rootRunId: "another-root", invocationPath: ["a"] }, inputs: { private: nestedValue }, outcomes: [] }, graph: childGraph }] };
    const orphanScopes = api.project(orphanReport);
    const orphanVisual = explorerModel.build(orphanScopes, orphanScopes[0]);
    assert.ok(orphanVisual.nodes.some(node => node.label.endsWith("private")));
    assert.ok(!orphanVisual.edges.some(edge => (edge.kind === "scope" || edge.kind === "captured") &&
        (edge.source.scope === orphanScopes[1].path || edge.target.scope === orphanScopes[1].path)));
    const explorer = new explorerModel.Explorer();
    explorer.load(updated, updated[0]);
    explorer.query("<unsafe>");
    assert.ok(explorer.matches().length > 0);
    explorer.query("consumer");
    const consumer = explorer.matches().find(node => node.label.includes("Consumer"));
    explorer.select(consumer);
    explorer.connectedOnly(true);
    assert.ok(explorer.connections().length > 0);
    assert.ok(explorer.scene().edges.length > 0);
    const width = explorer.viewport().width;
    explorer.zoomIn();
    assert.ok(explorer.viewport().width < width);
    explorer.fit();
    explorer.load(updated, updated[1]);
    assert.ok(explorer.graph().nodes.every(node => node.scope.includes("First")));
    explorer.dispose();
    assert.equal(explorer.graph().nodes.length, 0);
    let disposeCanvas;
    const canvasKo = { bindingHandlers: {}, computed: fn => { fn(); return { dispose() {} }; },
        utils: { domNodeDisposal: { addDisposeCallback: (element, callback) => { disposeCanvas = callback; } } } };
    function element(tag) {
        return { tag, attributes: {}, children: [], events: {}, textContent: "",
            setAttribute(key, value) { this.attributes[key] = String(value); },
            getAttribute(key) { return this.attributes[key]; },
            appendChild(child) { this.children.push(child); },
            replaceChildren() { this.children = []; },
            addEventListener(name, handler) { this.events[name] = handler; },
            removeEventListener(name) { delete this.events[name]; },
            contains(node) { return this.children.includes(node); },
            closest() { return null; },
            getBoundingClientRect() { return { width: 400, height: 300 }; },
            setPointerCapture() {}, focus() {} };
    }
    const document = { activeElement: null, createElementNS: (namespace, tag) => element(tag) };
    let canvasFactory;
    vm.runInNewContext(fs.readFileSync(path.join(operator, "models/reportexplorercanvas.js"), "utf8"),
        { define: (deps, factory) => { canvasFactory = factory; }, document, Math });
    canvasFactory(canvasKo, i18n);
    const testExplorer = new explorerModel.Explorer();
    testExplorer.load(updated, updated[0]);
    const canvas = element("svg");
    canvasKo.bindingHandlers.operatorReportExplorer.init(canvas, () => testExplorer);
    assert.ok(canvas.children.some(child => child.attributes.role === "button"));
    const unsafeNode = canvas.children.find(child => child.children.some(nested => nested.textContent && nested.textContent.includes("<root>")));
    assert.ok(unsafeNode);
    const nodeButton = canvas.children.find(child => child.attributes.class && child.attributes.class.includes("operator-explorer-node"));
    nodeButton.events.keydown({ key: "Enter", preventDefault() {} });
    assert.ok(testExplorer.selected());
    const beforePan = testExplorer.viewport().x;
    canvas.events.keydown({ target: canvas, key: "ArrowRight", preventDefault() {} });
    assert.ok(testExplorer.viewport().x > beforePan);
    disposeCanvas();
    assert.equal(canvas.children.length, 0);
    assert.equal(Object.keys(canvas.events).length, 0);
    testExplorer.dispose();
    const view = fs.readFileSync(path.join(operator, "views/reports.html"), "utf8");
    assert.doesNotMatch(view, /data-bind="[^"]*\bhtml\s*:/);
    assert.match(view, /text: value/);

    const pager = load(path.join(core, "models/pager.js"), { ko, "models/i18n": i18n });
    const allowed = ko.observable(true);
    const session = { generation: ko.observable(1), grants: ko.observable([]), isSignedIn: ko.observable(true),
        hasGrant: () => allowed() };
    let lists = [], details = [];
    const service = { ...api, list: () => { const item = deferred(); lists.push(item); return item.promise; },
        get: () => { const item = deferred(); details.push(item); return item.promise; } };
    const ViewModel = load(path.join(operator, "viewmodels/reports.js"), { ko, "models/session": session,
        "models/i18n": i18n, "models/pager": pager, "modules/operator/models/reports": service,
        "modules/operator/models/reportexplorer": explorerModel });
    const model = new ViewModel();
    model.activate(); await tick();
    lists[0].resolve({ ok: true, data: { reports: { page: 1, pageCount: 1, total: 1, items: [{ id: "one" }] } } });
    await tick();
    const first = model.open({ id: "one" }); await tick();
    const second = model.open({ id: "two" }); await tick();
    details[1].resolve({ ok: true, data: report }); await second;
    details[0].resolve({ ok: true, data: { root: { run: {}, graph: { name: "stale" } } } }); await first;
    assert.match(model.selectedScope().label, /<root>/);
    assert.ok(model.explorer.graph().nodes.length > 0);
    const pending = model.open({ id: "one" }); await tick();
    session.generation(2); await tick();
    assert.equal(model.scopes().length, 0);
    assert.equal(model.explorer.graph().nodes.length, 0);
    assert.equal(model.detailLoading(), false);
    details[2].resolve({ ok: true, data: report }); await pending;
    assert.equal(model.scopes().length, 0);
    allowed(false); await tick();
    lists[1].resolve({ ok: true, data: { reports: { page: 1, pageCount: 1, total: 1, items: [{ id: "private" }] } } });
    await tick();
    assert.equal(model.items().length, 0);
    assert.equal(model.loading(), false);
    allowed(true); await tick();
    lists[2].resolve({ ok: false, message: "denied" }); await tick();
    assert.equal(model.message(), "denied");
    model.dispose();
    assert.equal(model.scopes().length, 0);
}
main().catch(error => { console.error(error); process.exitCode = 1; });
