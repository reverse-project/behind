# Operator entity documents 1.0.0

The [schema](../../schemas/operator-entity-1.0.0.schema.json) defines a
`schemaVersion`, versioned `id`, `name` and `definition`. Definitions include
nodes, fixtures, ports, triggers and data models. Data-model fields have
`name`, `type`, `required` and `identifier`; names must be nonempty and unique,
and at least one required field must be an identifier. Domain validation also
enforces unique names.

Saving appends a revision; activation is separate. Dataset records are described
in [dataset storage](./operator-data-storage-1.0.0.md).
