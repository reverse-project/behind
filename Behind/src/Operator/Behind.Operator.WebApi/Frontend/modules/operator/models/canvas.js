define(["ko", "models/i18n"], function (ko, i18n) {
    "use strict";
    var ns = "http://www.w3.org/2000/svg";
    var categories = [
        { name: "input", icon: "fa-right-to-bracket" },
        { name: "fixture", icon: "fa-cube" },
        { name: "trigger", icon: "fa-bolt" },
        { name: "generator", icon: "fa-wand-magic-sparkles" },
        { name: "text", icon: "fa-font" },
        { name: "encoding", icon: "fa-code" },
        { name: "datetime", icon: "fa-calendar-days" },
        { name: "math", icon: "fa-calculator" },
        { name: "json", icon: "fa-brackets-curly" },
        { name: "xml", icon: "fa-code" },
        { name: "html", icon: "fa-code" },
        { name: "yaml", icon: "fa-file-lines" },
        { name: "archive", icon: "fa-file-zipper" },
        { name: "collection", icon: "fa-list" },
        { name: "http", icon: "fa-globe" },
        { name: "query", icon: "fa-magnifying-glass" },
        { name: "dataModel", icon: "fa-table" },
        { name: "classification", icon: "fa-tags" },
        { name: "subgraph", icon: "fa-diagram-project" },
        { name: "output", icon: "fa-right-from-bracket" },
        { name: "other", icon: "fa-puzzle-piece" }
    ];
    var kindCategories = { inputs: "input", fixtures: "fixture", triggers: "trigger", outputs: "output",
        subgraphs: "subgraph", datasets: "dataModel" };

    function capabilityCategory(key) {
        key = (key || "").replace(/\.execution$/, "");
        if (key.startsWith("operator.dataset.")) { return "dataModel"; }
        if (key.startsWith("operator.generator.")) { return "generator"; }
        if (/^operator\.transform\.(string|template|merge|regex-filter)$/.test(key)) { return "text"; }
        if (/^operator\.transform\.(convert|hash|hmac)$/.test(key)) { return "encoding"; }
        if (/^operator\.transform\.(date|time|datetime)(\.|$)/.test(key)) { return "datetime"; }
        if (key === "operator.transform.calculate") { return "math"; }
        if (key.startsWith("operator.transform.") && (key.includes("-json") || key === "operator.transform.json")) { return "json"; }
        if (key.startsWith("operator.transform.") && (key.includes("-xml") || key === "operator.transform.xml")) { return "xml"; }
        if (key === "operator.transform.parse-html") { return "html"; }
        if (key.startsWith("operator.transform.") && (key.includes("-yaml") || key === "operator.transform.yaml")) { return "yaml"; }
        if (key === "operator.transform.compression" || key === "operator.transform.decompression" || key.startsWith("operator.transform.") && key.includes("-archive")
            || /^operator\.transform\.(compress|decompress)-(zip|tar|gzip|tgz|tar-gz|xz|tar-xz)$/.test(key)) { return "archive"; }
        if (key.startsWith("operator.collection.")) { return "collection"; }
        if (key.startsWith("operator.http.")) { return "http"; }
        if (key.startsWith("operator.query.")) { return "query"; }
        if (key.startsWith("operator.classification.")) { return "classification"; }
        return "other";
    }

    function category(kind, capabilityKey) {
        var name = kindCategories[kind] || capabilityCategory(capabilityKey);
        var found = categories.find(function (item) { return item.name === name; });
        return { name: found.name, icon: found.icon, order: categories.indexOf(found),
            label: i18n.tOr("operator.category." + found.name, found.name) };
    }

    function describe(graph, capabilities, childGraph) {
        if (!graph) { return { nodes: [], edges: [], dependencies: [] }; }
        var nodes = [], edges = [];
        function add(kind, id, label, inputs, outputs, capabilityKey) {
            var key = kind + ":" + id;
            var position = graph.layout && graph.layout[key];
            var node = { kind: kind, id: id, key: key, label: label || id, inputs: inputs, outputs: outputs,
                x: position ? Number(position.x) : 0, y: position ? Number(position.y) : 0 };
            if (!position) {
                var column = kind === "fixtures" || kind === "inputs" || kind === "triggers" ? 0 : kind === "outputs" ? 2 : 1;
                var previous = nodes.filter(function (item) { return item.column === column; }).at(-1);
                node.x = 48 + column * 320;
                node.y = previous ? previous.y + 110 + (previous.inputs.length + previous.outputs.length) * 28 : 48;
            }
            node.category = category(kind, capabilityKey);
            node.column = kind === "fixtures" || kind === "inputs" || kind === "triggers" ? 0 : kind === "outputs" ? 2 : 1;
            nodes.push(node);
            return node;
        }
        graph.inputs.forEach(function (item) {
            add("inputs", item.name, item.name, [], [{ name: item.name, type: item.type,
                binding: { kind: "graphInput", port: item.name } }]);
        });
        graph.fixtures.forEach(function (item) {
            add("fixtures", item.id, item.name, [], [{ name: "value", type: item.value.kind,
                binding: { kind: "fixture", fixtureId: item.id } }]);
        });
        graph.triggers.forEach(function (item) {
            add("triggers", item.id, item.name || item.kind, [], []);
        });
        graph.nodes.forEach(function (item) {
            var capability = item.datasetCapability || capabilities.find(function (entry) {
                return entry.key === item.capability.key && entry.version === item.capability.version;
            });
            var inputs = capability ? capability.inputs : Object.keys(item.inputs).map(function (name) { return { name: name }; });
            var outputs = capability ? capability.outputs : [];
            add("nodes", item.id, item.name || item.capability.key, inputs.map(function (port) {
                return { name: port.name, type: port.type, binding: item.inputs[port.name] };
            }), outputs.map(function (port) {
                return { name: port.name, type: port.type, binding: { kind: "output", nodeId: item.id, port: port.name } };
            }), item.capability.key);
        });
        graph.subgraphs.forEach(function (item) {
            var child = childGraph(item.childGraphId);
            var inputs = child ? child.inputs : Object.keys(item.inputs).map(function (name) { return { name: name }; });
            var outputs = child ? Object.keys(item.outputMappings).map(function (name) {
                var port = child.outputs.find(function (output) { return output.name === item.outputMappings[name]; });
                return { name: name, type: port && port.type, binding: { kind: "output", nodeId: item.id, port: name } };
            }) : [];
            add("subgraphs", item.id, item.name, inputs.map(function (port) {
                return { name: port.name, type: port.type, binding: item.inputs[port.name] };
            }), outputs);
        });
        function definition(scope, reference, visited) {
            if (!reference || !reference.entity || reference.entity.kind !== "node") { return null; }
            for (var index = 0; index < reference.invocationPath.length; index++) {
                var invocation = scope.subgraphs.find(function (item) { return item.id === reference.invocationPath[index]; });
                scope = invocation && childGraph(invocation.childGraphId);
                if (!scope) { return null; }
            }
            var identity = scope.id.key + "@" + scope.id.version + ":" + reference.entity.nodeId;
            if (visited.has(identity)) { return null; }
            visited.add(identity);
            var found = scope.nodes.find(function (node) { return node.id === reference.entity.nodeId; });
            if (found) { return found; }
            var reused = scope.reusedNodes.find(function (node) { return node.id === reference.entity.nodeId; });
            return reused ? definition(scope, reused.definition, visited) : null;
        }
        graph.reusedNodes.forEach(function (item) {
            var source = definition(graph, item.definition, new Set());
            var capability = source && capabilities.find(function (entry) {
                return entry.key === source.capability.key && entry.version === source.capability.version;
            });
            var inputs = capability ? capability.inputs : Object.keys(item.inputs).map(function (name) { return { name: name }; });
            add("reusedNodes", item.id, item.name, inputs.map(function (port) {
                return { name: port.name, type: port.type, binding: item.inputs[port.name] };
            }), (capability ? capability.outputs : []).map(function (port) {
                return { name: port.name, type: port.type, binding: { kind: "output", nodeId: item.id, port: port.name } };
            }), source && source.capability.key);
        });
        graph.outputs.forEach(function (item) {
            add("outputs", item.name, item.name, [{ name: item.name, type: item.type, binding: item.value }], []);
        });
        nodes.forEach(function (target) {
            target.inputs.forEach(function (input) {
                var binding = input.binding;
                if (!binding) { return; }
                var source = nodes.find(function (item) {
                    return binding.kind === "fixture" && item.kind === "fixtures" && item.id === binding.fixtureId ||
                        binding.kind === "graphInput" && item.kind === "inputs" && item.id === binding.port ||
                        binding.kind === "output" && (item.kind === "nodes" || item.kind === "subgraphs" || item.kind === "reusedNodes") && item.id === binding.nodeId;
                });
                var port = source && source.outputs.find(function (output) {
                    return binding.kind !== "output" || output.name === binding.port;
                });
                if (port) {
                    edges.push({ from: source.key, output: port.name, to: target.key, input: input.name,
                        target: { kind: target.kind, id: target.id, port: input.name } });
                }
            });
        });
        var dependencies = graph.dependencies.map(function (edge) {
            var from = nodes.find(function (node) { return node.id === edge.source && ["nodes", "subgraphs", "reusedNodes"].includes(node.kind); });
            var to = nodes.find(function (node) { return node.id === edge.target && ["nodes", "subgraphs", "reusedNodes"].includes(node.kind); });
            return from && to ? { from: from.key, to: to.key } : null;
        }).filter(Boolean);
        return { nodes: nodes, edges: edges, dependencies: dependencies };
    }

    function cyclic(graph, from, to) {
        var visited = new Set();
        function reaches(key) {
            if (key === from) { return true; }
            if (visited.has(key)) { return false; }
            visited.add(key);
            return graph.edges.concat(graph.dependencies).some(function (edge) { return edge.from === key && reaches(edge.to); });
        }
        return reaches(to);
    }

    function mount(element, owner) {
        var viewport = document.createElement("div"), world = document.createElement("div");
        var lines = document.createElementNS(ns, "svg"), cards = document.createElement("div");
        viewport.className = "operator-canvas-viewport";
        world.className = "operator-canvas-world";
        lines.classList.add("operator-canvas-edges");
        cards.className = "operator-canvas-cards";
        world.append(lines, cards);
        viewport.append(world);
        element.append(viewport);
        var empty = document.createElement("div"), emptyIcon = document.createElement("div");
        var emptyTitle = document.createElement("strong"), emptyHelp = document.createElement("span");
        empty.className = "operator-canvas-empty";
        emptyIcon.className = "operator-canvas-empty-icon";
        emptyIcon.textContent = "✦";
        emptyIcon.setAttribute("aria-hidden", "true");
        emptyTitle.textContent = i18n.t("operator.canvas.emptyTitle");
        emptyHelp.textContent = i18n.t("operator.canvas.emptyHelp");
        empty.append(emptyIcon, emptyTitle, emptyHelp);
        element.append(empty);
        var pan = { x: 32, y: 32 }, scale = 0.8, graph = { nodes: [], edges: [], dependencies: [] };
        var drag = null, selected = null, selectedEdge = null, disposed = false, cardElements = new Map(), ports = new Map();
        function transform() { world.style.transform = "translate(" + pan.x + "px," + pan.y + "px) scale(" + scale + ")"; }
        function zoom(factor) {
            var x = viewport.clientWidth / 2, y = viewport.clientHeight / 2;
            var next = Math.max(0.2, Math.min(2, scale * factor));
            pan.x = x - (x - pan.x) * next / scale; pan.y = y - (y - pan.y) * next / scale;
            scale = next; transform();
        }
        var toolbar = document.createElement("div");
        toolbar.className = "operator-canvas-toolbar btn-group";
        [{ label: "operator.canvas.zoomIn", text: "+", action: function () { zoom(1.2); } },
            { label: "operator.canvas.zoomOut", text: "−", action: function () { zoom(1 / 1.2); } },
            { label: "operator.canvas.fit", text: "□", action: function () {
                if (!graph.nodes.length) { pan = { x: 32, y: 32 }; scale = 0.8; transform(); return; }
                var minX = Math.min.apply(null, graph.nodes.map(function (node) { return node.x; }));
                var minY = Math.min.apply(null, graph.nodes.map(function (node) { return node.y; }));
                var maxX = Math.max.apply(null, graph.nodes.map(function (node) { return node.x + 240; }));
                var maxY = Math.max.apply(null, graph.nodes.map(function (node) {
                    var card = cardElements.get(node.key);
                    return node.y + (card ? card.offsetHeight : 180);
                }));
                scale = Math.max(0.2, Math.min(1, (viewport.clientWidth - 64) / (maxX - minX), (viewport.clientHeight - 64) / (maxY - minY)));
                pan = { x: 32 - minX * scale, y: 32 - minY * scale }; transform();
            } }].forEach(function (item) {
            var button = document.createElement("button");
            button.type = "button"; button.className = "btn btn-sm btn-outline-secondary";
            button.textContent = item.text; button.title = i18n.t(item.label);
            button.setAttribute("aria-label", i18n.t(item.label)); button.addEventListener("click", item.action);
            toolbar.append(button);
        });
        element.append(toolbar);
        function portKey(node, direction, name) { return JSON.stringify([node, direction, name]); }
        function coordinates(node, direction, port) {
            var card = cardElements.get(node), dot = ports.get(portKey(node, direction, port));
            if (!card || !dot) { return null; }
            return { x: parseFloat(card.style.left) + dot.offsetLeft + dot.offsetWidth / 2,
                y: parseFloat(card.style.top) + dot.offsetTop + dot.offsetHeight / 2 };
        }
        function redrawEdges() {
            lines.replaceChildren();
            graph.dependencies.forEach(function (edge) {
                var from = cardElements.get(edge.from), to = cardElements.get(edge.to);
                if (!from || !to) { return; }
                var path = document.createElementNS(ns, "path");
                path.setAttribute("d", "M" + (parseFloat(from.style.left) + 240) + "," + (parseFloat(from.style.top) + 24) +
                    " L" + parseFloat(to.style.left) + "," + (parseFloat(to.style.top) + 24));
                path.classList.add("operator-canvas-dependency");
                lines.append(path);
            });
            graph.edges.forEach(function (edge, index) {
                var from = coordinates(edge.from, "out", edge.output), to = coordinates(edge.to, "in", edge.input);
                if (!from || !to) { return; }
                var bend = Math.max(50, Math.abs(to.x - from.x) / 2);
                var path = document.createElementNS(ns, "path");
                path.setAttribute("d", "M" + from.x + "," + from.y + " C" + (from.x + bend) + "," + from.y +
                    " " + (to.x - bend) + "," + to.y + " " + to.x + "," + to.y);
                path.classList.add("operator-canvas-edge");
                if (selectedEdge === index) { path.classList.add("selected"); }
                path.addEventListener("pointerdown", function (event) {
                    event.stopPropagation(); selectedEdge = index; selected = null; redrawEdges(); element.focus();
                });
                lines.append(path);
            });
        }
        function render() {
            if (drag) { return; }
            var focusedCard = document.activeElement && document.activeElement.closest(".operator-canvas-node");
            var focusedKey = focusedCard && focusedCard === document.activeElement && focusedCard.dataset.key;
            graph = describe(owner.canvasGraph(), owner.capabilities(), owner.childGraph);
            empty.hidden = graph.nodes.length > 0;
            cards.replaceChildren(); cardElements.clear(); ports.clear();
            graph.nodes.forEach(function (node) {
                var card = document.createElement("div"), header = document.createElement("div");
                card.className = "operator-canvas-node" + (selected === node.key ? " selected" : "");
                card.dataset.kind = node.kind;
                card.dataset.category = node.category.name;
                card.style.left = node.x + "px"; card.style.top = node.y + "px";
                card.dataset.key = node.key;
                card.tabIndex = 0;
                header.className = "operator-canvas-header";
                var icon = document.createElement("span"), glyph = document.createElement("i"), title = document.createElement("span");
                icon.className = "operator-category-icon";
                icon.setAttribute("aria-hidden", "true");
                glyph.className = "fa-solid " + node.category.icon;
                icon.append(glyph);
                title.textContent = node.label;
                header.append(icon, title);
                card.append(header);
                var kind = document.createElement("div");
                kind.className = "operator-canvas-kind";
                kind.textContent = node.category.label;
                card.append(kind);
                function side(direction, list) {
                    list.forEach(function (port) {
                        var row = document.createElement("div"), dot = document.createElement("button"), label = document.createElement("span");
                        row.className = "operator-canvas-port " + direction;
                        dot.type = "button";
                        dot.className = "operator-canvas-dot";
                        dot.dataset.node = node.key; dot.dataset.direction = direction; dot.dataset.port = port.name;
                        dot.setAttribute("aria-label", (direction === "out" ? i18n.t("operator.outputs") : i18n.t("operator.inputs")) + ": " + port.name);
                        label.textContent = port.name + (port.type ? " (" + i18n.tOr("operator.option." + port.type, port.type) + ")" : "");
                        if (direction === "in") { row.append(dot, label); } else { row.append(label, dot); }
                        card.append(row);
                        ports.set(portKey(node.key, direction, port.name), dot);
                    });
                }
                side("in", node.inputs); side("out", node.outputs);
                card.addEventListener("pointerdown", function (event) {
                    if (event.target.closest(".operator-canvas-dot")) { return; }
                    event.stopPropagation();
                    if (!owner.selectEntity(node.kind, node.id)) { return; }
                    selected = node.key; selectedEdge = null;
                    if (owner.canEdit() && event.button === 0) {
                        drag = { kind: "node", node: node, x: event.clientX, y: event.clientY, left: node.x, top: node.y, moved: false };
                        element.setPointerCapture(event.pointerId);
                    }
                    card.focus();
                });
                card.addEventListener("keydown", function (event) {
                    if (event.key === "Enter") { owner.selectEntity(node.kind, node.id); }
                });
                cards.append(card); cardElements.set(node.key, card);
            });
            redrawEdges();
            if (focusedKey && cardElements.has(focusedKey)) { cardElements.get(focusedKey).focus(); }
        }
        viewport.addEventListener("pointerdown", function (event) {
            var dot = event.target.closest(".operator-canvas-dot");
            if (dot && owner.canEdit() && dot.dataset.direction === "out") {
                drag = { kind: "connection", node: dot.dataset.node, port: dot.dataset.port };
                var sourceNode = graph.nodes.find(function (node) { return node.key === drag.node; });
                var source = sourceNode.outputs.find(function (port) { return port.name === drag.port; });
                graph.nodes.forEach(function (node) {
                    node.inputs.forEach(function (port) {
                        var target = ports.get(portKey(node.key, "in", port.name));
                        if (source.type && source.type === port.type && !cyclic(graph, sourceNode.key, node.key)) {
                            target.classList.add("compatible");
                        }
                    });
                });
                element.setPointerCapture(event.pointerId);
                event.preventDefault();
            } else if (event.target === viewport || event.target === world) {
                drag = { kind: "pan", x: event.clientX, y: event.clientY, left: pan.x, top: pan.y };
                selected = null; selectedEdge = null;
                element.setPointerCapture(event.pointerId);
            }
        });
        element.addEventListener("pointermove", function (event) {
            if (!drag) { return; }
            if (drag.kind === "pan") {
                pan.x = drag.left + event.clientX - drag.x; pan.y = drag.top + event.clientY - drag.y; transform();
            } else if (drag.kind === "node") {
                var card = cardElements.get(drag.node.key);
                var dx = (event.clientX - drag.x) / scale, dy = (event.clientY - drag.y) / scale;
                if (Math.abs(dx) + Math.abs(dy) > 3) { drag.moved = true; }
                card.style.left = (drag.left + dx) + "px"; card.style.top = (drag.top + dy) + "px";
                redrawEdges();
            } else if (drag.kind === "connection") {
                redrawEdges();
                var from = coordinates(drag.node, "out", drag.port), rect = viewport.getBoundingClientRect();
                if (from) {
                    var x = (event.clientX - rect.left - pan.x) / scale, y = (event.clientY - rect.top - pan.y) / scale;
                    var preview = document.createElementNS(ns, "path");
                    preview.setAttribute("d", "M" + from.x + "," + from.y + " L" + x + "," + y);
                    preview.classList.add("operator-canvas-preview"); lines.append(preview);
                }
            }
        });
        viewport.addEventListener("dragover", function (event) { if (owner.canEdit()) { event.preventDefault(); } });
        viewport.addEventListener("drop", function (event) {
            event.preventDefault();
            if (!owner.canEdit()) { return; }
            var payload = event.dataTransfer.getData("application/operator-item");
            if (!payload) { return; }
            var item;
            try { item = JSON.parse(payload); }
            catch (error) {
                if (!(error instanceof SyntaxError)) { throw error; }
                owner.message(i18n.t("operator.canvas.invalidDrop"));
                return;
            }
            if (!item || !["nodes", "fixtures", "inputs", "outputs", "triggers"].includes(item.kind) || typeof item.key !== "string") {
                owner.message(i18n.t("operator.canvas.invalidDrop"));
                return;
            }
            var rect = viewport.getBoundingClientRect();
            var clamp = function (value) { return Math.max(-1000000, Math.min(1000000, Math.round(value / 16) * 16)); };
            owner.addCanvasItem(item.kind, item.key, {
                x: clamp((event.clientX - rect.left - pan.x) / scale),
                y: clamp((event.clientY - rect.top - pan.y) / scale)
            });
        });
        element.addEventListener("pointerup", function (event) {
            if (!drag) { return; }
            var current = drag; drag = null;
            if (current.kind === "node" && current.moved) {
                var card = cardElements.get(current.node.key);
                var clamp = function (value) { return Math.max(-1000000, Math.min(1000000, Math.round(value / 16) * 16)); };
                owner.positionEntity(current.node.key, { x: clamp(parseFloat(card.style.left)), y: clamp(parseFloat(card.style.top)) });
            } else if (current.kind === "connection") {
                var target = document.elementFromPoint(event.clientX, event.clientY);
                target = target && target.closest(".operator-canvas-dot");
                if (target && target.dataset.direction === "in") {
                    var sourceNode = graph.nodes.find(function (node) { return node.key === current.node; });
                    var targetNode = graph.nodes.find(function (node) { return node.key === target.dataset.node; });
                    var source = sourceNode && sourceNode.outputs.find(function (port) { return port.name === current.port; });
                    var input = targetNode && targetNode.inputs.find(function (port) { return port.name === target.dataset.port; });
                    if (source && input && source.type && source.type === input.type && !cyclic(graph, sourceNode.key, targetNode.key)) {
                        if ((!input.binding && targetNode.kind !== "reusedNodes") ||
                            window.confirm(i18n.t("operator.confirm.replaceBinding", [input.name]))) {
                            owner.bindCanvas(source, { kind: targetNode.kind, id: targetNode.id, port: input.name });
                        }
                    } else { owner.message(i18n.t("operator.canvas.incompatible")); }
                }
            }
            render();
        });
        element.addEventListener("pointercancel", function () { drag = null; render(); });
        viewport.addEventListener("wheel", function (event) {
            event.preventDefault();
            var rect = viewport.getBoundingClientRect(), x = event.clientX - rect.left, y = event.clientY - rect.top;
            var next = Math.max(0.2, Math.min(2, scale * Math.exp(-event.deltaY * 0.001)));
            pan.x = x - (x - pan.x) * next / scale; pan.y = y - (y - pan.y) * next / scale;
            scale = next; transform();
        }, { passive: false });
        element.addEventListener("keydown", function (event) {
            if (event.target.closest("input, textarea, select, button")) { return; }
            if (event.key === "Delete" && selectedEdge !== null && owner.canEdit()) {
                var edge = graph.edges[selectedEdge];
                if (edge.target.kind === "outputs") { owner.message(i18n.t("operator.canvas.editOutput")); return; }
                owner.disconnectCanvas(edge.target); selectedEdge = null; event.preventDefault(); render();
            } else if (selected && owner.canEdit()) {
                var node = graph.nodes.find(function (item) { return item.key === selected; });
                if (!node) { return; }
                if (event.key === "Delete") {
                    if (!owner.selectEntity(node.kind, node.id)) { return; }
                    owner.removeEntity();
                    event.preventDefault(); render();
                } else if (["ArrowLeft", "ArrowRight", "ArrowUp", "ArrowDown"].includes(event.key)) {
                    var x = node.x + (event.key === "ArrowLeft" ? -16 : event.key === "ArrowRight" ? 16 : 0);
                    var y = node.y + (event.key === "ArrowUp" ? -16 : event.key === "ArrowDown" ? 16 : 0);
                    owner.positionEntity(node.key, { x: Math.max(-1000000, Math.min(1000000, x)),
                        y: Math.max(-1000000, Math.min(1000000, y)) });
                    event.preventDefault();
                }
            }
        });
        var selectionChange = owner.selectedEntity.subscribe(function (item) {
            if (!item || item.kind === "graph") {
                selected = null;
                if (!drag) { render(); }
                return;
            }
            var identity = item.field.children().find(function (field) {
                return field.name === (item.kind === "inputs" || item.kind === "outputs" ? "name" : "id");
            });
            selected = identity ? item.kind + ":" + identity.read() : null;
            requestAnimationFrame(function () {
                if (disposed || drag || !selected) { return; }
                render();
                var card = cardElements.get(selected);
                if (!card) { return; }
                var left = pan.x + parseFloat(card.style.left) * scale;
                var top = pan.y + parseFloat(card.style.top) * scale;
                var right = left + card.offsetWidth * scale;
                var bottom = top + card.offsetHeight * scale;
                var margin = 24;
                if (left < margin) { pan.x += margin - left; }
                else if (right > viewport.clientWidth - margin) { pan.x -= right - viewport.clientWidth + margin; }
                if (top < margin) { pan.y += margin - top; }
                else if (bottom > viewport.clientHeight - margin) { pan.y -= bottom - viewport.clientHeight + margin; }
                transform();
            });
        });
        var effect = ko.computed(render);
        transform();
        return function () { disposed = true; selectionChange.dispose(); effect.dispose(); };
    }
    ko.bindingHandlers.operatorCanvas = {
        init: function (element, valueAccessor) {
            var dispose = mount(element, valueAccessor());
            ko.utils.domNodeDisposal.addDisposeCallback(element, dispose);
            return { controlsDescendantBindings: true };
        }
    };
    return { describe: describe, cyclic: cyclic, category: category };
});
