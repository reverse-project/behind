define(function () {
    function index(catalog) {
        return new Map(catalog.map(function (item) { return [item.id.key, item]; }));
    }

    function entity(catalog, id, type) {
        var item = catalog.get(id);
        return item && item.definition.definitionType === type ? item : undefined;
    }

    function datasetCapability(model, operation) {
        var fields = model.definition.fields.map(function (field) {
            return { name: field.name, type: field.type, required: field.required };
        });
        return {
            key: "operator.dataset." + model.id.key + "." + String(model.id.version) + "." + operation,
            version: "1.0.0",
            inputs: operation === "read" ? fields.filter(function (_, index) {
                return model.definition.fields[index].identifier;
            }) : fields,
            outputs: fields
        };
    }

    function project(graph, catalog) {
        var byId = index(catalog);
        function find(id, type) {
            return entity(byId, id, type);
        }
        return {
            id: graph.id, name: graph.name, errorPolicy: graph.errorPolicy,
            dependencies: graph.dependencies, classification: graph.classification,
            subgraphs: graph.subgraphs, layout: graph.layout, reusedNodes: [],
            nodes: graph.nodes.map(function (item) {
                var definition = find(item.entityId, item.datasetOperation ? "dataModel" : "node");
                var dataset = definition && item.datasetOperation ? datasetCapability(definition, item.datasetOperation) : null;
                return {
                    id: item.id, name: definition ? definition.name : item.entityId,
                    capability: dataset || (definition ? definition.definition.capability : { key: "", version: "" }),
                    datasetCapability: dataset,
                    inputs: item.inputs, errorPolicy: item.errorPolicy
                };
            }),
            fixtures: graph.fixtures.map(function (item) {
                var definition = find(item.entityId, "fixture");
                return { id: item.id, name: definition ? definition.name : item.entityId,
                    value: definition ? definition.definition.value : { kind: "" } };
            }),
            inputs: graph.inputs.map(function (item) {
                var definition = find(item.entityId, "port");
                return { name: item.name, type: definition ? definition.definition.type : "",
                    required: definition ? definition.definition.required : false };
            }),
            outputs: graph.outputs.map(function (item) {
                var definition = find(item.entityId, "port");
                return { name: item.name, type: definition ? definition.definition.type : "", value: item.value };
            }),
            triggers: graph.triggers.map(function (item) {
                var definition = find(item.entityId, "trigger");
                return { id: item.id, name: definition ? definition.name : item.entityId,
                    kind: definition ? definition.definition.kind : "",
                    parameters: definition ? definition.definition.parameters : {} };
            })
        };
    }

    function missing(graph, catalog) {
        var byId = index(catalog);
        return ["nodes", "fixtures", "inputs", "outputs", "triggers"].flatMap(function (kind) {
            var type = { nodes: "node", fixtures: "fixture", inputs: "port", outputs: "port", triggers: "trigger" }[kind];
            return graph[kind].filter(function (item) {
                return !entity(byId, item.entityId, kind === "nodes" && item.datasetOperation ? "dataModel" : type);
            })
                .map(function (item) { return item.entityId; });
        });
    }

    return { project: project, missing: missing, datasetCapability: datasetCapability };
});
