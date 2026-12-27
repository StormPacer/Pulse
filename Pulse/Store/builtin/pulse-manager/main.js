const { state, computed, column, row, text, spacer, each, show, scroll, key, toggle, theme, Space, FontSize, Height, Style } = pulse.kit;

const manager = pulse.manager;
const MUTED = "#9aa4b2";
const WARN = "#ffb35c";
const BAD = "#ff6b6b";
const STATUS = {
    Loaded: ["running", "#7cf27c"],
    Disabled: ["disabled", MUTED],
    Failed: ["failed", BAD],
    DependencyFailed: ["dependency failed", BAD],
    MissingDependency: ["missing dependency", WARN],
    DependencyCycle: ["dependency cycle", WARN],
    DuplicateId: ["duplicate id", WARN],
    Invalid: ["invalid mod.json", WARN],
};

const entries = state(manager.entries());
const selectedKey = state(null);
const refresh = () => entries(manager.entries());
manager.onChange(refresh);

const byKey = computed(() => new Map(entries().map(e => [e.key, e])));
const sorted = computed(() => [...entries()].sort((a, b) =>
    a.kind !== b.kind ? (a.kind === "mod" ? -1 : 1) : a.name.localeCompare(b.name, undefined, { sensitivity: "base" })));
const SETTINGS = "@settings";
const selected = computed(() => selectedKey() && selectedKey() !== SETTINGS ? byKey().get(selectedKey()) ?? null : null);
const settings = state(manager.settings());

const escape = s => String(s ?? "").replace(/[\u200e\u200f\u202a-\u202e\u2066-\u2069\ufeff]/g, "").replace(/</g, "<\u200b");
const color = (c, s) => `<color=${c}>${s}</color>`;
const status = e => { const [label, c] = STATUS[e.status] ?? ["not loaded", MUTED]; return color(c, label); };
const errors = e => e.errorCount ? `  ${color(BAD, `${e.errorCount} error${e.errorCount > 1 ? "s" : ""}`)}` : "";

function summary() {
    const list = entries();
    const running = list.filter(e => e.status === "Loaded").length;
    const problems = list.filter(e => !["Loaded", "Disabled", "Ready"].includes(e.status)).length;
    return `${running} of ${list.length} running${problems ? `, ${color(WARN, `${problems} with problems`)}` : ""}`;
}

function modRow(entry) {
    const current = () => byKey().get(entry.key) ?? entry;
    const enabled = state(entry.enabled);
    return row({
        direction: "row", align: "center", gap: Space.Sm, height: Height.Lg, paddingLeft: Space.Md, paddingRight: Space.Sm,
        bg: "round", bgColor: () => selectedKey() === entry.key ? theme.accentSoft : "#ffffff0a",
        hover: { bgColor: "#ffffff1e" }, transition: { bgColor: 120 },
        onClick: () => { selectedKey(entry.key); refresh(); },
    }, [
        text({
            text: () => {
                const e = current();
                const version = e.version ? `  ${color(MUTED, escape(e.version))}` : "";
                const kind = e.kind === "script" ? `  ${color(MUTED, "script")}` : "";
                return `<b>${escape(e.name)}</b><size=75%>${version}${kind}  ${status(e)}${errors(e)}</size>`;
            },
            grow: 1, wrap: false, overflow: "ellipsis", fontSize: FontSize.Lg,
        }),
        show(() => current().screens.length > 0 && current().status === "Loaded", () => key({
            text: escape(current().screens[0].text), width: 22, height: Height.Sm, fontSize: FontSize.Sm, style: Style.Truncate,
            onClick: () => manager.openScreen(current().screens[0].id),
        })),
        toggle({ value: enabled, disabled: () => !current().canToggle, onChange: v => manager.setEnabled(entry.key, v) }),
    ]);
}

function main() {
    return row({ justify: "center", align: "stretch", grow: 1 }, [column({ width: 104, paddingTop: Space.Md, paddingBottom: Space.Md, gap: Space.Sm }, [
        row({ style: Style.Row }, [
            text({ text: () => summary(), grow: 1, fontSize: FontSize.Md }),
            key({ text: "Reload all", width: 22, height: Height.Md, fontSize: FontSize.Sm, onClick: () => manager.reloadAll() }),
            key({
                text: "Settings", width: 18, height: Height.Md, fontSize: FontSize.Sm, active: () => selectedKey() === SETTINGS,
                onClick: () => { settings(manager.settings()); selectedKey(selectedKey() === SETTINGS ? null : SETTINGS); },
            }),
        ]),
        show(() => entries().length === 0, () => text({
            text: color(MUTED, "No JS mods yet. Install some from the store on the left, or put a mod in UserData/Pulse/mods/<folder>/ with a mod.json."),
            style: Style.Small, wrap: true,
        })),
        scroll({ grow: 1, gap: Space.Xxs }, [each(sorted, modRow, { key: e => `${e.key}|${e.enabled}` })]),
    ])]);
}

function section(title, body) {
    return body ? text({ text: `<b>${title}</b>\n${body}`, style: Style.Small }) : null;
}

function detailsView() {
    const e = selected.peek();
    const patchLines = e.patches.map(p => {
        const state = p.active ? color("#7dff7d", "on") : `${color(BAD, "off")}${p.disabledReason ? ` (${escape(p.disabledReason)})` : ""}`;
        const extra = [p.errors ? color(BAD, `${p.errors} errors`) : null, p.offThread ? `${p.offThread} off-thread` : null].filter(Boolean).join(", ");
        return `${escape(p.target)} <i>${p.kind}</i> ${state}  ${color(MUTED, `${p.calls} calls, avg ${p.avgMs.toFixed(3)} ms, max ${p.maxMs.toFixed(1)} ms`)}${extra ? `, ${extra}` : ""}`;
    });
    return column({ style: Style.Panel, grow: 1, enter: { opacity: 0, translateX: -4, duration: 180 } }, [
        text({ text: `<b>${escape(e.name)}</b>${e.version ? `  ${color(MUTED, escape(e.version))}` : ""}`, fontSize: FontSize.Md, style: Style.Truncate }),
        text({ text: color(MUTED, `${e.kind === "script" ? "Loose script" : "Mod id"} ${escape(e.id)}${e.author ? `, by ${escape(e.author)}` : ""}`), style: [Style.Small, Style.Truncate] }),
        text({ text: `${status(e)}${e.status === "Loaded" ? color(MUTED, `  loaded in ${e.loadMs} ms`) : ""}${e.message ? `\n${color(WARN, escape(e.message))}` : ""}`, style: Style.Small }),
        scroll({ grow: 1, gap: Space.Sm }, [
            e.description ? text({ text: escape(e.description), style: Style.Small }) : null,
            section("Requires", e.requires.map(escape).join(", ")),
            section("Uses if present", e.optional.map(escape).join(", ")),
            section("Permissions", e.permissions.map(escape).join(", ")),
            section(`Patches (${e.patches.length})`, patchLines.join("\n")),
            section(e.errorCount ? `Recent errors (${e.errorCount}, newest first)` : "Errors",
                e.errorCount ? e.errors.map(x => `${color(BAD, "•")} ${escape(x)}`).join("\n") : color(MUTED, "None.")),
        ]),
        e.screens.length ? row({ style: Style.Row, gap: Space.Sm }, e.screens.map(sc => key({
            text: escape(sc.text), height: Height.Sm, fontSize: FontSize.Xs, grow: 1, disabled: e.status !== "Loaded",
            onClick: () => manager.openScreen(sc.id),
        }))) : null,
        row({ style: Style.Row }, [
            spacer(),
            key({ text: "Refresh", width: 14, height: Height.Sm, fontSize: FontSize.Xs, onClick: refresh }),
            key({ text: "Close", width: 12, height: Height.Sm, fontSize: FontSize.Xs, onClick: () => selectedKey(null) }),
        ]),
    ]);
}

function settingRow(name, label, help) {
    return row({ style: Style.Row, gap: Space.Md }, [
        text({ text: `${label}\n<size=80%>${color(MUTED, help)}</size>`, grow: 1, style: Style.Small }),
        toggle({ value: state(settings.peek()[name]), onChange: v => { manager.setSetting(name, v); settings(manager.settings()); } }),
    ]);
}

function settingsView() {
    return column({ style: Style.Panel, grow: 1, gap: Space.Md, enter: { opacity: 0, translateX: -4, duration: 180 } }, [
        text({ text: "<b>Settings</b>", fontSize: FontSize.Md }),
        settingRow("hotReload", "Reload mods when their files change", "Edit a mod and see the change in game right away."),
        settingRow("verboseLogging", "Detailed logging", "Write more to the log. Useful when making mods."),
        spacer(),
        row({ style: Style.Row }, [
            spacer(),
            key({ text: "Close", width: 12, height: Height.Sm, fontSize: FontSize.Xs, onClick: () => selectedKey(null) }),
        ]),
    ]);
}

function right() {
    return row({ justify: "start", align: "stretch", grow: 1 }, [column({ width: 72, padding: [1.2, 2, 2.4, 2], gap: Space.Sm }, [
        show(() => selectedKey() === SETTINGS ? SETTINGS : null, settingsView),
        show(() => selectedKey() === SETTINGS ? null : selected() ? `${selected().key}|${selected().errorCount}|${selected().status}|${selected().screens.length}` : "none",
            value => value === "none"
                ? text({ text: color(MUTED, "Select a mod to see its details, patches and errors."), style: Style.Small, marginTop: Space.Lg })
                : detailsView()),
    ])]);
}

pulse.kit.slot("pulse.manager.main", main, { onOpen: refresh });
pulse.kit.slot("pulse.manager.right", right);
