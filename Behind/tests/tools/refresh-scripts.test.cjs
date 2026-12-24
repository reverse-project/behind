const assert = require("node:assert/strict");
const { spawnSync } = require("node:child_process");
const fs = require("node:fs");
const os = require("node:os");
const path = require("node:path");
const { test } = require("node:test");

const tools = path.resolve(__dirname, "../../tools");
const deployments = {
    "refresh-web.sh": [
        ["core-tools", "web-database-migrator", "web"],
        ["core-tools", "web-database-migrator", "web"]
    ],
    "refresh-site-fse.sh": [
        ["sites/fse-tools", "sites/fse-database-migrator", "sites/fse"],
        ["site-fse-tools", "site-fse-database-migrator", "site-fse"]
    ],
    "refresh-site-rpdothu.sh": [
        ["sites/rpdothu-tools", "sites/rpdothu-database-migrator", "sites/rpdothu"],
        ["site-rpdothu-tools", "site-rpdothu-database-migrator", "site-rpdothu"]
    ],
    "refresh-site-behinddothu.sh": [
        ["sites/behinddothu-tools", "sites/behinddothu-database-migrator", "sites/behinddothu"],
        ["site-behinddothu-tools", "site-behinddothu-database-migrator", "site-behinddothu"]
    ]
};
const defaultRepository = "ghcr.io/reverse-project/behind";
const customRepository = "registry.example:5000/team/behind";

function runScript(script, args = [], overrides = {}) {
    const directory = fs.mkdtempSync(path.join(os.tmpdir(), "behind-refresh-test-"));
    try {
        const log = path.join(directory, "commands");
        fs.writeFileSync(path.join(directory, "podman"), `#!/usr/bin/env bash
set -eu
entry="podman $*"
printf '%s\\n' "$entry" >> "$COMMAND_LOG"
if [[ -n "$FAIL_MATCH" && "$entry" == *"$FAIL_MATCH"* ]]; then exit 17; fi
if [[ "$1" == compose && "\${2:-}" == --profile && "\${4:-}" == config ]]; then
    printf 'services:\\n'
    while read -r service image; do
        if [[ "$service" == "$MISMATCH_SERVICE" ]]; then image=wrong; fi
        printf '  %s:\\n    image: "%s/%s:latest"\\n' "$service" "$BEHIND_REPOSITORY" "$image"
        if [[ "$service" == core-tools && "$DUPLICATE_IMAGE" == 1 ]]; then
            printf '    image: ignored\\n'
        fi
        if [[ "$service" == core-tools && "$LARGE_CONFIG" == 1 ]]; then
            printf '%*s\\n' 131072 ''
        fi
    done <<'SERVICES'
${Object.values(deployments).flatMap(([images, services]) => services.map((service, index) => `${service} ${images[index]}`)).join("\n")}
SERVICES
    printf 'networks:\\n  default:\\n'
    printf 'complete\\n' >> "$CONFIG_LOG"
    if [[ "$CONFIG_FAIL_AFTER_OUTPUT" == 1 ]]; then exit 17; fi
fi
`, { mode: 0o755 });
        const result = spawnSync("bash", [path.join(tools, script), ...args], {
            cwd: directory,
            env: {
                ...process.env,
                PATH: `${directory}${path.delimiter}${process.env.PATH}`,
                COMMAND_LOG: log,
                CONFIG_LOG: path.join(directory, "config-log"),
                FAIL_MATCH: "",
                MISMATCH_SERVICE: "",
                DUPLICATE_IMAGE: "",
                LARGE_CONFIG: "",
                CONFIG_FAIL_AFTER_OUTPUT: "",
                ...overrides
            },
            encoding: "utf8"
        });
        const commands = fs.existsSync(log) ? fs.readFileSync(log, "utf8").trimEnd().split("\n") : [];
        const configLog = path.join(directory, "config-log");
        const completedConfigs = fs.existsSync(configLog) ? fs.readFileSync(configLog, "utf8").trimEnd().split("\n").length : 0;
        return { ...result, commands, completedConfigs };
    } finally {
        fs.rmSync(directory, { recursive: true, force: true });
    }
}

function deploymentCommands(images, services, repository) {
    return [
        ...services.map(() => "podman compose --profile init config"),
        ...images.map(image => `podman pull ${repository}/${image}:latest`),
        `podman compose --profile init run --rm ${services[0]}`,
        `podman compose --profile init run --rm ${services[1]}`,
        `podman compose up -d --force-recreate --no-deps ${services[2]}`
    ];
}

test("each deployment verifies, pulls, configures, migrates and recreates in order", () => {
    for (const [script, [images, services]] of Object.entries(deployments)) {
        for (const [args, repository] of [
            [[], defaultRepository],
            [["registry.example:5000"], "registry.example:5000/reverse-project/behind"],
            [["registry.example:5000", customRepository], customRepository]
        ]) {
            const result = runScript(script, args);
            assert.equal(result.status, 0, result.stderr);
            assert.deepEqual(result.commands, [
                `podman login ${repository.split("/")[0]}`,
                ...deploymentCommands(images, services, repository)
            ]);
            assert.match(result.stdout, /\[7\/7\] Recreating/);
            assert.match(result.stdout, /Refreshed/);
        }
    }
});

test("refresh-all logs in once and refreshes all deployments in order", () => {
    const result = runScript("refresh-all.sh", ["registry.example:5000", customRepository]);
    assert.equal(result.status, 0, result.stderr);
    assert.deepEqual(result.commands, [
        "podman login registry.example:5000",
        ...Object.values(deployments).flatMap(([images, services]) => deploymentCommands(images, services, customRepository))
    ]);
    assert.match(result.stdout, /\[4\/4\] Running refresh-site-behinddothu.sh/);
    assert.match(result.stdout, /Refreshed all 4 deployments/);
});

test("errors stop refresh before subsequent operations", () => {
    for (const failure of [
        "podman login",
        "podman pull ghcr.io/reverse-project/behind/core-tools:latest",
        "podman pull ghcr.io/reverse-project/behind/web-database-migrator:latest",
        "podman pull ghcr.io/reverse-project/behind/web:latest",
        "run --rm core-tools",
        "run --rm web-database-migrator",
        "up -d --force-recreate --no-deps web"
    ]) {
        const result = runScript("refresh-web.sh", [], { FAIL_MATCH: failure });
        assert.equal(result.status, 17, `${failure}: ${result.stderr}`);
        assert.ok(result.commands.at(-1).includes(failure));
        assert.match(result.stderr, /ERROR/);
        assert.doesNotMatch(result.stdout, /Refreshed web/);
    }
});

test("Compose image lookup consumes all output and selects the first matching image", () => {
    const result = runScript("refresh-web.sh", [], { LARGE_CONFIG: "1", DUPLICATE_IMAGE: "1" });
    assert.equal(result.status, 0, result.stderr);
    assert.equal(result.completedConfigs, 3);
    assert.match(result.stdout, /Refreshed web/);
});

test("Compose provider failure after output stops refresh before pulls", () => {
    const result = runScript("refresh-web.sh", [], { CONFIG_FAIL_AFTER_OUTPUT: "1" });
    assert.notEqual(result.status, 0);
    assert.equal(result.completedConfigs, 1);
    assert.equal(result.commands.some(command => command.startsWith("podman pull ")), false);
    assert.doesNotMatch(result.stdout, /Refreshed web/);
});

test("mismatched Compose images stop refresh before pulls or runs", () => {
    for (const service of deployments["refresh-web.sh"][1]) {
        const result = runScript("refresh-web.sh", [], { MISMATCH_SERVICE: service });
        assert.notEqual(result.status, 0);
        assert.match(result.stderr, /Compose service .* expected/);
        assert.equal(result.commands.some(command => command.startsWith("podman pull ")), false);
        assert.equal(result.commands.some(command => command.includes(" run --rm ")), false);
    }
});

test("refresh-all stops after the first failed deployment", () => {
    const result = runScript("refresh-all.sh", [], { FAIL_MATCH: "run --rm site-fse-database-migrator" });
    assert.equal(result.status, 17);
    assert.equal(result.commands.filter(command => command.startsWith("podman login ")).length, 1);
    assert.ok(result.commands.includes("podman compose up -d --force-recreate --no-deps web"));
    assert.ok(result.commands.at(-1).includes("run --rm site-fse-database-migrator"));
    assert.equal(result.commands.some(command => command.includes("site-rpdothu")), false);
    assert.doesNotMatch(result.stdout, /Refreshed all/);
});

test("invalid registry and repository combinations fail before login", () => {
    for (const script of ["refresh-web.sh", "refresh-all.sh"]) {
        for (const args of [
            ["https://example.com"],
            ["registry.example/path"],
            ["registry.example", "other.example/team/behind"],
            ["registry.example", "registry.example/"]
        ]) {
            const result = runScript(script, args);
            assert.notEqual(result.status, 0);
            assert.match(result.stderr, /ERROR/);
            assert.deepEqual(result.commands, []);
        }
    }
});
