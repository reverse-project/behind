const assert = require("node:assert/strict");
const { spawnSync } = require("node:child_process");
const fs = require("node:fs");
const os = require("node:os");
const path = require("node:path");
const { test } = require("node:test");

const chart = path.resolve(__dirname, "../../examples/helm/behind");

function render(args = []) {
    const result = spawnSync("helm", ["template", "behind", chart, ...args], { encoding: "utf8" });
    assert.equal(result.status, 0, result.stderr);
    return result.stdout;
}

function initScript(manifest, name, root) {
    const init = manifest.indexOf(`        - name: ${name}`);
    const scriptStart = manifest.indexOf("            - |\n", init) + "            - |\n".length;
    const scriptEnd = manifest.indexOf("\n          securityContext:", scriptStart);
    assert.ok(init >= 0 && scriptStart >= 0 && scriptEnd > scriptStart);
    return manifest.slice(scriptStart, scriptEnd)
        .replace(/^ {14}/gm, "")
        .replaceAll("/app/config", path.join(root, "config"))
        .replaceAll("/backend-config", path.join(root, "backend"));
}

function configureScript(manifest, root) {
    return initScript(manifest, "configure-backends", root);
}

function runConfigure(script) {
    return spawnSync("sh", ["-ec", script], { encoding: "utf8" });
}

function write(directory, name, content) {
    fs.mkdirSync(directory, { recursive: true });
    fs.writeFileSync(path.join(directory, name), content);
}

function read(directory, name) {
    return fs.readFileSync(path.join(directory, name), "utf8");
}

function secretConfig(manifest, name) {
    const encoded = manifest.match(new RegExp(`  ${name}: "([^"]+)"`));
    assert.ok(encoded, `missing encoded Secret key ${name}`);
    return Buffer.from(encoded[1], "base64").toString("utf8");
}

test("Helm config transitions reconcile chart files and fail closed on unknown legacy state", () => {
    const root = fs.mkdtempSync(path.join(os.tmpdir(), "helm-config-"));
    const config = path.join(root, "config");
    const backend = path.join(root, "backend");
    try {
        const script = configureScript(render(["--set", "postgresql.enabled=true", "--set", "valkey.enabled=true"]), root);
        const postgres = '{"Database":{"Provider":"Postgres"},"ConnectionStrings":{"DefaultConnection":"initial"}}';
        const redis = '{"Caching":{"Provider":"RedisCompatible"},"ConnectionStrings":{"CachingConnection":"old"}}';

        write(backend, "database.json", postgres);
        write(backend, "caching.json", redis);
        assert.equal(runConfigure(script).status, 0);
        assert.equal(read(config, "database.json"), postgres);
        assert.equal(read(config, "caching.json"), redis);

        const rotatedPostgres = postgres.replace("initial", "rotated");
        const rotatedRedis = redis.replace("old", "rotated");
        write(backend, "database.json", rotatedPostgres);
        write(backend, "caching.json", rotatedRedis);
        assert.equal(runConfigure(script).status, 0);
        assert.equal(read(config, "database.json"), rotatedPostgres);
        assert.equal(read(config, "caching.json"), rotatedRedis);

        const operatorConfig = `${rotatedPostgres.slice(0, -1)},"operator":"keep"}`;
        write(config, "database.json", operatorConfig);
        write(backend, "database.json", rotatedPostgres.replace("rotated", "new"));
        const modified = runConfigure(script);
        assert.notEqual(modified.status, 0);
        assert.match(modified.stdout + modified.stderr, /will not be overwritten/);
        assert.equal(read(config, "database.json"), operatorConfig);

        write(config, "database.json", rotatedPostgres);
        fs.rmSync(path.join(backend, "database.json"));
        fs.rmSync(path.join(backend, "caching.json"));
        const disable = configureScript(render(), root);
        assert.equal(runConfigure(disable).status, 0);
        assert.equal(fs.existsSync(path.join(config, "database.json")), false);
        assert.equal(fs.existsSync(path.join(config, "caching.json")), false);

        write(config, "database.json", '{"Database":{"Provider":"Postgres"},"operator":"preserve"}');
        const legacy = runConfigure(disable);
        assert.notEqual(legacy.status, 0);
        assert.match(legacy.stderr + legacy.stdout, /ownership cannot be verified/);
        assert.equal(read(config, "database.json"), '{"Database":{"Provider":"Postgres"},"operator":"preserve"}');
    } finally {
        fs.rmSync(root, { recursive: true, force: true });
    }
});

test("operator SQLite configuration is not overwritten based on provider alone", () => {
    const root = fs.mkdtempSync(path.join(os.tmpdir(), "helm-config-"));
    try {
        const config = path.join(root, "config");
        const backend = path.join(root, "backend");
        const script = configureScript(render(["--set", "postgresql.enabled=true"]), root);
        const operatorDatabase = '{"Database":{"Provider":"Sqlite"},"ConnectionStrings":{"OperatorConnection":"keep"}}';
        write(config, "database.json", operatorDatabase);
        write(backend, "database.json", '{"Database":{"Provider":"Postgres"}}');

        const result = runConfigure(script);
        assert.notEqual(result.status, 0);
        assert.match(result.stdout + result.stderr, /will not be overwritten/);
        assert.equal(read(config, "database.json"), operatorDatabase);
    } finally {
        fs.rmSync(root, { recursive: true, force: true });
    }
});

test("operator memory caching configuration is not overwritten based on provider alone", () => {
    const root = fs.mkdtempSync(path.join(os.tmpdir(), "helm-config-"));
    try {
        const config = path.join(root, "config");
        const backend = path.join(root, "backend");
        const script = configureScript(render(["--set", "valkey.enabled=true"]), root);
        const operatorCache = '{"Caching":{"Provider":"Memory"},"ConnectionStrings":{"OperatorConnection":"keep"}}';
        write(config, "caching.json", operatorCache);
        write(backend, "caching.json", '{"Caching":{"Provider":"RedisCompatible"}}');

        const result = runConfigure(script);
        assert.notEqual(result.status, 0);
        assert.match(result.stdout + result.stderr, /will not be overwritten/);
        assert.equal(read(config, "caching.json"), operatorCache);
    } finally {
        fs.rmSync(root, { recursive: true, force: true });
    }
});

test("legacy config matching the previous generated Secret can be transitioned safely", () => {
    const root = fs.mkdtempSync(path.join(os.tmpdir(), "helm-config-"));
    try {
        const config = path.join(root, "config");
        const backend = path.join(root, "backend");
        const script = configureScript(render(), root);
        const legacyDatabase = '{"Database":{"Provider":"Postgres"},"ConnectionStrings":{"DefaultConnection":"old"}}';
        const legacyCache = '{"Caching":{"Provider":"RedisCompatible"},"ConnectionStrings":{"CachingConnection":"old"}}';
        write(config, "database.json", legacyDatabase);
        write(config, "caching.json", legacyCache);
        write(backend, "previous-database.json", legacyDatabase);
        write(backend, "previous-caching.json", legacyCache);

        const result = runConfigure(script);
        assert.equal(result.status, 0, result.stderr);
        assert.equal(fs.existsSync(path.join(config, "database.json")), false);
        assert.equal(fs.existsSync(path.join(config, "caching.json")), false);
    } finally {
        fs.rmSync(root, { recursive: true, force: true });
    }
});

test("disabling then re-enabling backends tracks and replaces generated SQLite and memory defaults", () => {
    const root = fs.mkdtempSync(path.join(os.tmpdir(), "helm-config-"));
    try {
        const config = path.join(root, "config");
        const backend = path.join(root, "backend");
        const enabledManifest = render(["--set", "postgresql.enabled=true", "--set", "valkey.enabled=true"]);
        const disabledManifest = render();
        const postgres = '{"Database":{"Provider":"Postgres"},"ConnectionStrings":{"DefaultConnection":"configured"}}';
        const redis = '{"Caching":{"Provider":"RedisCompatible"},"ConnectionStrings":{"CachingConnection":"configured"}}';
        write(backend, "database.json", postgres);
        write(backend, "caching.json", redis);
        assert.equal(runConfigure(configureScript(enabledManifest, root)).status, 0);

        fs.rmSync(path.join(backend, "database.json"));
        fs.rmSync(path.join(backend, "caching.json"));
        assert.equal(runConfigure(configureScript(disabledManifest, root)).status, 0);
        const sqlite = '{"Database":{"Provider":"Sqlite"},"ConnectionStrings":{"DefaultConnection":"sqlite"}}';
        const memory = '{"Caching":{"Provider":"Memory"}}';
        write(config, ".helm-database.json", sqlite);
        write(config, ".helm-caching.json", memory);
        write(config, "database.json", sqlite);
        write(config, "caching.json", memory);

        write(backend, "database.json", postgres);
        write(backend, "caching.json", redis);
        assert.equal(runConfigure(configureScript(enabledManifest, root)).status, 0);
        assert.equal(read(config, "database.json"), postgres);
        assert.equal(read(config, "caching.json"), redis);
    } finally {
        fs.rmSync(root, { recursive: true, force: true });
    }
});

test("stale pending markers do not claim operator configuration on retry", () => {
    const root = fs.mkdtempSync(path.join(os.tmpdir(), "helm-config-"));
    try {
        const config = path.join(root, "config");
        const manifest = render();
        const configure = configureScript(manifest, root);
        assert.equal(runConfigure(configure).status, 0);

        const files = {
            "database.json": '{"Database":{"Provider":"Sqlite"},"ConnectionStrings":{"DefaultConnection":"operator.db"}}',
            "caching.json": '{"Caching":{"Provider":"Memory"},"ConnectionStrings":{"Custom":"preserve"}}'
        };
        for (const [name, content] of Object.entries(files)) {
            write(config, `.helm-pending-${name}`, "");
            write(config, name, content);
        }

        assert.equal(runConfigure(configure).status, 0);
        assert.equal(runConfigure(configure).status, 0);
        for (const [name, content] of Object.entries(files)) {
            assert.equal(read(config, name), content);
            assert.equal(fs.existsSync(path.join(config, `.helm-${name}`)), false);
            assert.equal(fs.existsSync(path.join(config, `.helm-pending-${name}`)), false);
        }
    } finally {
        fs.rmSync(root, { recursive: true, force: true });
    }
});

test("interrupted generation retains matching snapshots without claiming operator files", () => {
    const root = fs.mkdtempSync(path.join(os.tmpdir(), "helm-config-"));
    try {
        const config = path.join(root, "config");
        const backend = path.join(root, "backend");
        const disabled = render();
        const enabled = render(["--set", "postgresql.enabled=true", "--set", "valkey.enabled=true"]);
        const defaults = {
            "database.json": '{"Database":{"Provider":"Sqlite"},"ConnectionStrings":{"DefaultConnection":"sqlite"}}',
            "caching.json": '{"Caching":{"Provider":"Memory"}}'
        };
        assert.match(disabled, /--track-generated-backend-configuration/);
        assert.doesNotMatch(disabled, /name: record-default-config/);
        assert.equal(runConfigure(configureScript(disabled, root)).status, 0);
        for (const [name, content] of Object.entries(defaults)) {
            write(config, `.helm-${name}`, content);
            write(config, name, content);
        }

        assert.equal(runConfigure(configureScript(disabled, root)).status, 0);
        for (const [name, content] of Object.entries(defaults)) {
            assert.equal(read(config, name), content);
            assert.equal(read(config, `.helm-${name}`), content);
        }
        write(backend, "database.json", '{"Database":{"Provider":"Postgres"}}');
        write(backend, "caching.json", '{"Caching":{"Provider":"RedisCompatible"}}');
        assert.equal(runConfigure(configureScript(enabled, root)).status, 0);

        write(config, ".helm-database.json", defaults["database.json"]);
        write(config, "database.json", '{"Database":{"Provider":"Sqlite"},"custom":true}');
        fs.rmSync(path.join(backend, "database.json"));
        fs.rmSync(path.join(backend, "caching.json"));
        assert.equal(runConfigure(configureScript(disabled, root)).status, 0);
        assert.equal(fs.existsSync(path.join(config, ".helm-database.json")), false);
        assert.match(read(config, "database.json"), /"custom":true/);
    } finally {
        fs.rmSync(root, { recursive: true, force: true });
    }
});

test("external PostgreSQL config and custom headless service ports are rendered consistently", () => {
    const external = render([
        "--set", "postgresql.existing.enabled=true",
        "--set", "postgresql.existing.host=postgres.example.com",
        "--set", "postgresql.existing.port=5544",
        "--set", "postgresql.existing.database=behind",
        "--set", "postgresql.existing.username=behind",
        "--set-string", "postgresql.existing." + "pass" + "word=chart-test-value"
    ]);
    assert.match(secretConfig(external, "database.json"), /Host=postgres\.example\.com;Port=5544/);
    assert.match(external, /name: configure-backends/);
    assert.match(external, /name: backend-config/);

    const bundled = render([
        "--set", "postgresql.enabled=true",
        "--set", "postgresql.service.port=5544",
        "--set", "valkey.enabled=true",
        "--set", "valkey.service.port=6380"
    ]);
    assert.match(bundled, /clusterIP: None\n  ports:\n    - name: postgres\n      port: 5432\n      targetPort: postgres/);
    assert.match(bundled, /name: behind-postgresql-client[\s\S]*?type: ClusterIP\n  ports:\n    - name: postgres\n      port: 5544\n      targetPort: postgres/);
    assert.match(bundled, /clusterIP: None\n  ports:\n    - name: valkey\n      port: 6379\n      targetPort: valkey/);
    assert.match(bundled, /name: behind-valkey-client[\s\S]*?type: ClusterIP\n  ports:\n    - name: valkey\n      port: 6380\n      targetPort: valkey/);
    assert.match(secretConfig(bundled, "database.json"), /Host=behind-postgresql-client;Port=5544/);
    assert.match(bundled, /containerPort: 5432/);
    assert.doesNotMatch(bundled, /containerPort: 5544/);
    assert.match(secretConfig(bundled, "caching.json"), /behind-valkey-client:6380/);
    assert.match(bundled, /containerPort: 6379/);
    assert.doesNotMatch(bundled, /containerPort: 6380/);
});

test("backend checksum tracks internally managed credential rotation", () => {
    const helpers = fs.readFileSync(path.join(chart, "templates/_helpers.tpl"), "utf8");
    const secret = fs.readFileSync(path.join(chart, "templates/backend-secret.yaml"), "utf8");
    assert.match(helpers, /managedPostgresqlPassword/);
    assert.match(helpers, /managedValkeyPassword/);
    assert.match(helpers, /externalPostgresqlPassword/);
    assert.match(helpers, /externalValkeyPassword/);
    assert.match(secret, /postgres-identity\.json/);
    assert.match(secret, /legacyPostgresHost/);
    assert.match(secret, /eq \(index \$legacyIdentity "host"\) \$legacyPostgresHost/);
    assert.match(secret, /"host" \$clientPostgresHost/);
    assert.match(secret, /Refusing to change the bundled PostgreSQL host, port, database, or username/);
    assert.match(secret, /Refusing to switch the bundled PostgreSQL client to a new password/);
});
