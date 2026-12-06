define(["ko", "models/i18n"], function (ko, i18n) {
    var namespace = "http://www.w3.org/2000/svg";
    function svg(tag, attributes, text) {
        var element = document.createElementNS(namespace, tag);
        Object.keys(attributes).forEach(function (key) { element.setAttribute(key, attributes[key]); });
        if (text !== undefined) { element.textContent = text; }
        return element;
    }
    ko.bindingHandlers.operatorReportExplorer = {
        init: function (element, accessor) {
            var model = accessor(), drag = null;
            function render() {
                var scene = model.scene(), active = document.activeElement;
                var focused = active && element.contains(active) ? active.getAttribute("data-key") : null;
                element.replaceChildren();
                scene.edges.forEach(function (item) {
                    var edge = svg("g", { "class": "operator-explorer-edge operator-explorer-edge-" + item.edge.kind,
                        tabindex: "0", role: "button", "data-key": item.edge.key,
                        "aria-label": item.edge.label + ": " + item.edge.source.label + " → " + item.edge.target.label });
                    var dx = item.target.x - item.source.x, dy = item.target.y - item.source.y;
                    var divisor = Math.max(Math.abs(dx) / 120, Math.abs(dy) / 40) || 1;
                    var startX = item.source.x + 120 + dx / divisor, startY = item.source.y + 40 + dy / divisor;
                    var endX = item.target.x + 120 - dx / divisor, endY = item.target.y + 40 - dy / divisor;
                    edge.appendChild(svg("line", { x1: startX, y1: startY, x2: endX, y2: endY }));
                    edge.appendChild(svg("path", { d: "M -9 -5 L 0 0 L -9 5",
                        transform: "translate(" + endX + " " + endY + ") rotate(" + Math.atan2(dy, dx) * 180 / Math.PI + ")" }));
                    edge.appendChild(svg("title", {}, item.edge.label));
                    edge.addEventListener("click", function () { model.selectEdge(item.edge); });
                    edge.addEventListener("keydown", function (event) {
                        if (event.key === "Enter" || event.key === " ") { event.preventDefault(); model.selectEdge(item.edge); }
                    });
                    element.appendChild(edge);
                    if (focused === item.edge.key) { edge.focus({ preventScroll: true }); }
                });
                scene.nodes.forEach(function (item) {
                    var node = svg("g", { "class": "operator-explorer-node" + (item.selected ? " operator-explorer-selected" : ""),
                        transform: "translate(" + item.x + " " + item.y + ")", tabindex: "0", role: "button",
                        "data-key": item.node.key, "aria-label": item.node.label + " · " + item.node.type + " · " + item.node.status,
                        "aria-pressed": item.selected ? "true" : "false" });
                    node.appendChild(svg("rect", { width: "240", height: "80", rx: "8" }));
                    var label = svg("svg", { x: "10", y: "10", width: "220", height: "60", overflow: "hidden" });
                    label.appendChild(svg("text", { x: "0", y: "16" }, item.node.label));
                    label.appendChild(svg("text", { x: "0", y: "39", "class": "operator-explorer-type" }, item.node.type + (item.node.status ? " · " + item.node.status : "")));
                    node.appendChild(label);
                    node.appendChild(svg("title", {}, item.node.label + "\n" + item.node.scope));
                    node.addEventListener("click", function () { model.select(item.node); });
                    node.addEventListener("keydown", function (event) {
                        if (event.key === "Enter" || event.key === " ") { event.preventDefault(); model.select(item.node); }
                    });
                    element.appendChild(node);
                    if (focused === item.node.key) { node.focus({ preventScroll: true }); }
                });
            }
            var drawing = ko.computed(render);
            var viewport = ko.computed(function () {
                var view = model.viewport();
                element.setAttribute("viewBox", [view.x, view.y, view.width, view.height].join(" "));
            });
            function down(event) {
                if (event.target.closest(".operator-explorer-node, .operator-explorer-edge")) { return; }
                drag = { x: event.clientX, y: event.clientY, view: model.viewport(), id: event.pointerId };
                element.setPointerCapture(event.pointerId);
            }
            function move(event) {
                if (!drag || drag.id !== event.pointerId) { return; }
                var box = element.getBoundingClientRect();
                if (!box.width || !box.height) { return; }
                var scale = Math.max(drag.view.width / box.width, drag.view.height / box.height);
                model.viewport({ x: drag.view.x - (event.clientX - drag.x) * scale, y: drag.view.y - (event.clientY - drag.y) * scale,
                    width: drag.view.width, height: drag.view.height });
            }
            function up() { drag = null; }
            function wheel(event) { event.preventDefault(); model.zoom(event.deltaY > 0 ? 1.25 : 0.8); }
            function keyboard(event) {
                if (event.target !== element) { return; }
                var view = model.viewport(), delta = { ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, -1], ArrowDown: [0, 1] }[event.key];
                if (delta) {
                    event.preventDefault();
                    model.viewport({ x: view.x + delta[0] * view.width / 10, y: view.y + delta[1] * view.height / 10, width: view.width, height: view.height });
                } else if (event.key === "+" || event.key === "=") { event.preventDefault(); model.zoomIn(); }
                else if (event.key === "-") { event.preventDefault(); model.zoomOut(); }
                else if (event.key === "0") { event.preventDefault(); model.fit(); }
            }
            element.setAttribute("aria-label", i18n.t("operator.reports.canvas"));
            element.addEventListener("pointerdown", down);
            element.addEventListener("pointermove", move);
            element.addEventListener("pointerup", up);
            element.addEventListener("pointercancel", up);
            element.addEventListener("wheel", wheel, { passive: false });
            element.addEventListener("keydown", keyboard);
            ko.utils.domNodeDisposal.addDisposeCallback(element, function () {
                drawing.dispose(); viewport.dispose(); drag = null;
                element.removeEventListener("pointerdown", down); element.removeEventListener("pointermove", move);
                element.removeEventListener("pointerup", up); element.removeEventListener("pointercancel", up);
                element.removeEventListener("wheel", wheel); element.removeEventListener("keydown", keyboard);
                element.replaceChildren();
            });
            return { controlsDescendantBindings: true };
        }
    };
});
