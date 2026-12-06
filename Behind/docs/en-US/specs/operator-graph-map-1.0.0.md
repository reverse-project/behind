# Operator graph maps 1.0.0

The [schema](../../schemas/operator-graph-map-1.0.0.schema.json) defines a graph
revision that references reusable Operator entities by stable `entityId` rather
than embedding their definitions. Node and fixture placements have their own
IDs; ports have graph-local names. Inputs, dependencies, subgraph invocations,
classification, error policies and layout belong to the graph map. Node input
bindings override defaults from the referenced entity.

At validation and execution, each referenced entity is resolved to its current
active version. An unavailable or deleted entity makes resolution fail. The
selected entity revisions are recorded with the run, and the same resolved
snapshot is used throughout that run. Scheduled jobs pin the graph revision,
but resolve entity versions anew at each execution; current permissions and
capabilities are checked before execution. Subgraph invocations pin their child
graph revisions.

Nodes may specify `datasetOperation` as `read` or `write` with an `entityId`
referring to a data model. The active model revision is pinned at validation
or execution. Reads require `Operator.Read`; writes also require
`Operator.Write`. Missing records, invalid values and conflicts fail the node.

Persisted graph revisions and graph reads use graph maps only.
`POST /operator/graph-maps` saves a map and
`POST /operator/graph-maps/validate` validates an unsaved map. Graph maps are
not converted from persisted graph bundles.
