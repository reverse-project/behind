const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const { test } = require("node:test");

const examples = path.resolve(__dirname, "../../examples");
const configurationFiles = [
    "database.json", "backend.json", "appsettings.json", "security.json",
    "frontend.json", "email.json", "caching.json"
];

function service(compose, name) {
    const match = compose.match(new RegExp(`^  ${name}:\\n((?:^(?:    .*| *)\\n|\\n)*)`, "m"));
    assert.ok(match, `missing service ${name}`);
    return match[1];
}

test("web Compose initializes configuration before mounting files without creating directories", () => {
    const compose = fs.readFileSync(path.join(examples, "container-compose/compose.yml"), "utf8");
    const tool = service(compose, "core-tools");
    for (const value of ["profiles:\n      - init", "- startup", "- create", "- --skip-existing",
        "- ./config:/app/config:Z", "- ./data:/app/data:Z"]) {
        assert.ok(tool.includes(value), value);
    }
    assert.match(compose, /x-behind-config-bind: &behind-config-bind\n  create_host_path: false\n  selinux: Z/);
    for (const [name, files] of [
        ["core-database-migrator", ["database.json", "backend.json"]],
        ["web-database-migrator", ["database.json", "backend.json"]],
        ["web", [...configurationFiles, "forum.json", "markdownviewer.json"]]
    ]) {
        const content = service(compose, name);
        for (const file of files) {
            assert.ok(content.includes(`source: ./config/${file}\n        target: /app/${file}\n        bind: *behind-config-bind`), file);
        }
    }
});

for (const [site, port, extraFiles] of [
    ["fse", 8081, []],
    ["rpdothu", 8082, []],
    ["behinddothu", 8083, ["databasemigrator.json", "forum.json", "markdownviewer.json", "fansub.json"]]
]) {
    test(`${site} Compose example matches refresh and initializes isolated configuration`, () => {
        const directory = path.join(examples, `container-compose-site-${site}`);
        const compose = fs.readFileSync(path.join(directory, "compose.yml"), "utf8");
        const tool = service(compose, `site-${site}-tools`);
        const migrator = service(compose, `site-${site}-database-migrator`);
        const app = service(compose, `site-${site}`);
        const prefix = "${BEHIND_REPOSITORY:-ghcr.io/reverse-project/behind}";

        assert.ok(tool.includes(`image: ${prefix}/sites/${site}-tools:latest`));
        assert.ok(migrator.includes(`image: ${prefix}/sites/${site}-database-migrator:latest`));
        assert.ok(app.includes(`image: ${prefix}/sites/${site}:latest`));
        for (const value of ["profiles:\n      - init", "- startup", "- create", "- --skip-existing",
            "- ./config:/app/config:Z", "- ./data:/app/data:Z"]) {
            assert.ok(tool.includes(value), value);
        }
        assert.ok(tool.includes(`http://localhost:${port}/`));
        assert.ok(app.includes(`\${BEHIND_PORT:-${port}}:8080`));
        for (const name of ["database.json", "backend.json"]) {
            assert.ok(migrator.includes(`source: ./config/${name}`));
            assert.ok(migrator.includes(`target: /app/${name}`));
        }
        assert.equal((migrator.match(/create_host_path: false/g) || []).length, 2);
        for (const name of [...configurationFiles, ...extraFiles]) {
            assert.ok(app.includes(`source: ./config/${name}`));
            assert.ok(app.includes(`target: /app/${name}`));
        }
        assert.ok(app.includes("create_host_path: false"));
        assert.equal((app.match(/bind: \*config-bind/g) || []).length, configurationFiles.length + extraFiles.length - 1);
        assert.ok(app.includes("- ./data:/app/data:Z"));
        assert.ok(migrator.includes("- ./data:/app/data:Z"));
        assert.ok(fs.existsSync(path.join(directory, "config/.gitkeep")));
        assert.ok(fs.existsSync(path.join(directory, "data/.gitkeep")));
        assert.match(fs.readFileSync(path.join(directory, ".gitignore"), "utf8"), /config\/\*\*/);
        assert.match(fs.readFileSync(path.join(directory, ".gitignore"), "utf8"), /data\/\*\*/);
    });
}
