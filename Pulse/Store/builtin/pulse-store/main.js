const {
    state, computed, batch, column, row, text, spacer, each, show, scroll, key, textInput, select, segmented, toggle,
    theme, Space, FontSize, Height, Style,
} = pulse.kit;

const store = pulse.store;
const API = `${store.url}/api`;
const GAME = store.gameVersion;
const WIDTH = 72;
const SORTS = [
    { value: "popular", label: "Most downloaded" },
    { value: "likes", label: "Most liked" },
    { value: "updated", label: "Recently updated" },
    { value: "newest", label: "Newest" },
];
const PERMISSIONS = {
    patch: "Changes how the game itself works",
    network: "Connects to the internet",
    songs: "Downloads and installs maps",
};
const MUTED = "#9aa4b2";
const WARN = "#f2cc60";
const BAD = "#ff7b72";

const query = state("");
const sort = state(pulse.config.get("sort", "popular"));
const verifiedOnly = state(pulse.config.get("verifiedOnly", false));
const view = state("browse");
const mods = state([]);
const total = state(0);
const loading = state(false);
const message = state("");
const selected = state(null);
const confirming = state(null);
const removing = state(null);
const installed = state(store.installed());
const storeInfo = state({});
const liked = state(new Set());
const working = state(new Set());

const escape = s => String(s ?? "").replace(/[\u200e\u200f\u202a-\u202e\u2066-\u2069\ufeff]/g, "").replace(/</g, "<\u200b");
const color = (c, s) => `<color=${c}>${s}</color>`;

function compareVersions(a, b) {
    const split = v => { const [main, pre] = String(v).split("+")[0].split("-", 2); return [main.split(".").map(Number), pre ?? null]; };
    const [am, ap] = split(a);
    const [bm, bp] = split(b);
    for (let i = 0; i < 3; i++) if ((am[i] || 0) !== (bm[i] || 0)) return (am[i] || 0) - (bm[i] || 0);
    if (ap === bp) return 0;
    if (ap === null) return 1;
    if (bp === null) return -1;
    return ap < bp ? -1 : 1;
}

const lower = id => String(id).toLowerCase();
const installedEntry = id => installed().find(m => lower(m.id) === lower(id) && (m.kind === "mod" || m.fromStore));
const fromStore = computed(() => installed().filter(m => m.fromStore));
const newer = (release, version) => !!release && compareVersions(release.version, version) > 0;
const updates = computed(() => fromStore().filter(m => {
    const info = storeInfo()[lower(m.id)];
    return info && newer(info.latest, m.version);
}));

function stateOf(mod) {
    if (working().has(lower(mod.id))) return "working";
    const entry = installedEntry(mod.id);
    if (!entry) return mod.latest ? "available" : "unavailable";
    if (!entry.fromStore) return "local";
    return newer(mod.latest, entry.version) ? "update" : "installed";
}

const ACTION_LABEL = { available: "Install", update: "Update", installed: "Installed", local: "Local copy", working: "…", unavailable: "Not available" };
const canAct = mod => ["available", "update"].includes(stateOf(mod));

async function get(path) {
    const res = await pulse.http.get(`${API}/${path}`, { json: true, timeoutMs: 20000 });
    if (!res.ok) throw new Error((res.json && res.json.error) || `the store answered ${res.status}`);
    if (!res.json || typeof res.json !== "object") throw new Error("the store isn't online at this address. Check StoreUrl in UserData/Pulse/config.json");
    return res.json;
}

let seq = 0;
async function search() {
    const mine = ++seq;
    batch(() => { loading(true); message(""); });
    try {
        const params = [`sort=${sort.peek()}`, "size=50", `game=${encodeURIComponent(GAME)}`];
        if (query.peek()) params.push(`q=${encodeURIComponent(query.peek())}`);
        if (verifiedOnly.peek()) params.push("verified=1");
        const data = await get(`mods?${params.join("&")}`);
        if (mine !== seq) return;
        batch(() => {
            mods(data.mods);
            total(data.total);
            if (data.total === 0) message(query.peek() ? "Nothing matches your search." : `No mods for Beat Saber ${escape(GAME)} yet.`);
        });
    } catch (e) {
        if (mine === seq) batch(() => { mods([]); message(color(BAD, `Couldn't reach the store: ${escape(e.message)}`)); });
    } finally {
        if (mine === seq) loading(false);
    }
}

async function refreshInstalled() {
    installed(store.installed());
    const ids = fromStore.peek().map(m => m.id);
    if (!ids.length) { storeInfo({}); return; }
    try {
        const data = await get(`mods?ids=${ids.map(encodeURIComponent).join(",")}&size=50&game=${encodeURIComponent(GAME)}`);
        storeInfo(Object.fromEntries(data.mods.map(m => [lower(m.id), m])));
    } catch (e) {
        console.warn(`Couldn't check for updates: ${e.message}`);
    }
}

async function loadLikes() {
    try {
        const data = await get(`likes?installId=${store.installId}`);
        liked(new Set(data.mods));
    } catch (e) {
        console.warn(`Couldn't load likes: ${e.message}`);
    }
}

async function toggleLike(mod) {
    const was = liked.peek().has(mod.id);
    try {
        const res = await pulse.http.post(`${API}/mods/${encodeURIComponent(mod.id)}/like`, { installId: store.installId, liked: !was }, { json: true });
        if (!res.ok) throw new Error((res.json && res.json.error) || `the store answered ${res.status}`);
        const next = new Set(liked.peek());
        if (was) next.delete(mod.id); else next.add(mod.id);
        batch(() => {
            liked(next);
            const update = m => m.id === mod.id ? Object.assign({}, m, { likes: res.json.likes }) : m;
            mods(mods.peek().map(update));
            if (selected.peek() && selected.peek().id === mod.id) selected(update(selected.peek()));
        });
    } catch (e) {
        message(color(BAD, escape(e.message)));
    }
}

function setWorking(id, on) {
    const next = new Set(working.peek());
    if (on) next.add(lower(id)); else next.delete(lower(id));
    working(next);
}

function versionsParam(list) {
    return list.map(m => `${encodeURIComponent(m.id)}@${encodeURIComponent(m.version)}`).join(",");
}

async function prepare(targets, title) {
    const all = installed.peek();
    const own = versionsParam(all.filter(m => m.fromStore && m.version));
    const local = versionsParam(all.filter(m => !m.fromStore && m.kind === "mod" && m.version));
    const constraints = encodeURIComponent(JSON.stringify(all.flatMap(m =>
        Object.entries(m.requires || {}).map(([id, range]) => ({ by: m.id, byName: m.name, id, range })))));
    const plan = new Map();
    const problems = new Set();
    const blocking = new Set();
    message("");
    for (const id of targets) {
        try {
            const data = await get(`resolve?id=${encodeURIComponent(id)}&game=${encodeURIComponent(GAME)}&pulse=${encodeURIComponent(store.pulseVersion)}&installed=${own}&local=${local}&constraints=${constraints}`);
            for (const item of data.plan) {
                const known = plan.get(lower(item.id));
                if (!known || newer(item.latest, known.latest.version)) plan.set(lower(item.id), item);
            }
            for (const p of data.problems) problems.add(p);
            for (const p of data.blocking || []) blocking.add(p);
        } catch (e) {
            problems.add(`${id}: ${e.message}`);
        }
    }
    if (plan.size === 0 && blocking.size === 0) {
        message(color(BAD, escape([...problems].join(" ") || "Nothing to install.")));
        return;
    }
    confirming({ title, plan: [...plan.values()], problems: [...problems], blocking: [...blocking] });
}

const prepareInstall = mod => prepare([mod.id], `${stateOf(mod) === "update" ? "Update" : "Install"} ${escape(mod.name)}?`);
const prepareUpdates = () => prepare(updates.peek().map(m => m.id), `Install ${updates.peek().length} update${updates.peek().length > 1 ? "s" : ""}?`);

async function install(item) {
    setWorking(item.id, true);
    try {
        await store.install({ id: item.id, version: item.latest.version, kind: item.kind, sha256: item.latest.sha256 });
        return true;
    } catch (e) {
        message(color(BAD, `${escape(item.name)}: ${escape(e.message)}`));
        return false;
    } finally {
        setWorking(item.id, false);
    }
}

async function confirmInstall() {
    const { plan } = confirming.peek();
    confirming(null);
    let done = 0;
    for (const item of plan) {
        if (!(await install(item))) break;
        done++;
    }
    if (done === plan.length) message(plan.length === 1
        ? `Installed ${escape(plan[0].name)} ${escape(plan[0].latest.version)}. It's running now.`
        : `Installed ${plan.length} mods. They're running now.`);
    refreshInstalled();
}

function dependentsOf(id) {
    return installed.peek().filter(m => lower(m.id) !== lower(id) && Object.keys(m.requires || {}).some(dep => lower(dep) === lower(id)));
}

function askUninstall(entry) {
    const dependents = dependentsOf(entry.id);
    if (dependents.length) removing({ entry, dependents });
    else uninstall(entry);
}

function removePanel() {
    const { entry, dependents } = removing.peek();
    const removable = dependents.filter(m => m.fromStore);
    const names = dependents.map(m => `<b>${escape(m.name)}</b>${m.fromStore ? "" : color(MUTED, " (your own copy)")}`).join(", ");
    return column({ style: Style.Panel, grow: 1, enter: { opacity: 0, scale: 0.97, duration: 180 } }, [
        text({ text: `<b>Remove ${escape(entry.name)}?</b>`, fontSize: FontSize.Md }),
        text({ text: color(WARN, `${names} ${dependents.length > 1 ? "need" : "needs"} it, and won't load without it.`), style: Style.Small }),
        spacer(),
        row({ style: Style.Row, gap: Space.Sm }, [
            removable.length ? key({ text: `<b>Remove all ${removable.length + 1}</b>`, width: 22, height: Height.Sm, active: true, onClick: () => {
                removing(null);
                for (const m of removable) uninstall(m);
                uninstall(entry);
            } }) : null,
            key({ text: "Remove anyway", width: 22, height: Height.Sm, onClick: () => { removing(null); uninstall(entry); } }),
            key({ text: "Cancel", width: 14, height: Height.Sm, onClick: () => removing(null) }),
        ]),
    ]);
}

function uninstall(entry) {
    try {
        store.uninstall(entry.id);
        if (selected.peek() && lower(selected.peek().id) === lower(entry.id)) selected(null);
        message(`Removed ${escape(entry.name)}. Its saved settings are kept.`);
    } catch (e) {
        message(color(BAD, escape(e.message)));
    }
    refreshInstalled();
}

function badge(release) {
    if (!release) return "";
    return release.verified ? color("#7ee787", "Verified") : color(WARN, "Unverified");
}

function actionKey(mod) {
    return key({
        text: () => ACTION_LABEL[stateOf(mod)], width: 16, height: Height.Sm, fontSize: FontSize.Xs,
        disabled: () => !canAct(mod),
        active: () => stateOf(mod) === "installed",
        onClick: () => prepareInstall(mod),
    });
}

function modRow(mod, index) {
    return row({
        style: Style.ListItem,
        bgColor: () => selected() && selected().id === mod.id ? theme.accentSoft : "#ffffff0a",
        transition: { bgColor: 120 },
        onClick: () => selected(mod),
        enter: { opacity: 0, translateY: 2, duration: 220, delay: Math.min(index.peek(), 12) * 20 },
    }, [
        column({ grow: 1, gap: Space.Xxs }, [
            text({ text: `<b>${escape(mod.name)}</b>  <size=80%>${color(MUTED, escape(mod.latest ? mod.latest.version : ""))}  ${badge(mod.latest)}</size>`, style: Style.Truncate, fontSize: FontSize.Md - 0.4 }),
            text({ text: `${color("#8fd3ff", escape(mod.author || mod.uploader.name))}  ${color(MUTED, `${mod.downloads} downloads  ♥ ${mod.likes}`)}`, style: Style.Truncate, fontSize: FontSize.Xs }),
        ]),
        actionKey(mod),
    ]);
}

function permissionLines(list) {
    if (!list.length) return "No special permissions.";
    return list.map(p => `<b>${escape(p)}</b>  ${color(MUTED, PERMISSIONS[p] || "")}`).join("\n");
}

function details() {
    const mod = selected.peek();
    const release = mod.latest;
    const small = t => text({ text: t, style: Style.Small });
    return column({ style: Style.Panel, grow: 1, enter: { opacity: 0, translateX: 4, duration: 200 } }, [
        text({ text: `<b>${escape(mod.name)}</b>  <size=80%>${color(MUTED, escape(release ? release.version : ""))}  ${badge(release)}</size>`, style: Style.Truncate, fontSize: FontSize.Md }),
        text({ text: `by ${color("#8fd3ff", escape(mod.author || mod.uploader.name))}  ${color(MUTED, `uploaded by ${escape(mod.uploader.name)}${mod.kind === "script" ? ", a script" : ""}`)}`, style: [Style.Small, Style.Truncate] }),
        !release ? small(color(BAD, `There's no release for Beat Saber ${escape(GAME)} yet.`))
            : !release.verified ? small(color(WARN, "Not checked by the admins yet. Only install it if you trust the uploader.")) : null,
        scroll({ grow: 1, gap: Space.Xs }, [
            small(escape(mod.description || "No description.")),
            release ? small(`<b>Permissions</b>\n${permissionLines(release.permissions)}`) : null,
            release && Object.keys(release.dependencies || {}).length
                ? small(`<b>Needs</b>  ${Object.entries(release.dependencies).map(([k, v]) => `${escape(k)} ${escape(v)}`).join(", ")}`) : null,
            release ? small(`<b>Beat Saber</b>  ${escape(release.gameVersions.join(", "))}`) : null,
            release && release.pulse ? small(`<b>Pulse</b>  ${escape(release.pulse)} ${color(MUTED, `(you have ${escape(store.pulseVersion)})`)}`) : null,
            release && release.changelog ? small(`<b>What's new</b>\n${escape(release.changelog)}`) : null,
        ]),
        row({ style: Style.Row, gap: Space.Sm }, [
            key({
                text: () => `<b>${ACTION_LABEL[stateOf(mod)]}</b>`, width: 20, height: Height.Sm,
                active: () => canAct(mod), disabled: () => !canAct(mod),
                onClick: () => prepareInstall(mod),
            }),
            show(() => ["installed", "update"].includes(stateOf(mod)), () => key({ text: "Uninstall", width: 16, height: Height.Sm, onClick: () => askUninstall(installedEntry(mod.id) || mod) })),
            key({ text: () => `${liked().has(mod.id) ? "♥" : "♡"} ${selected() ? selected().likes : mod.likes}`, width: 12, height: Height.Sm, active: () => liked().has(mod.id), onClick: () => toggleLike(mod) }),
            spacer(),
            key({ text: "Back", width: 12, height: Height.Sm, onClick: () => selected(null) }),
        ]),
    ]);
}

function planLine(item) {
    const from = item.installed ? `${color(MUTED, escape(item.installed))} → ` : "";
    return `<b>${escape(item.name)}</b>  ${from}${escape(item.latest.version)}  <size=80%>${badge(item.latest)}</size>`;
}

function confirmPanel() {
    const { title, plan, problems, blocking } = confirming.peek();
    const perms = [...new Set(plan.flatMap(m => m.latest.permissions))];
    const unverified = plan.filter(m => !m.latest.verified);
    const small = t => text({ text: t, style: Style.Small });
    return column({ style: Style.Panel, grow: 1, enter: { opacity: 0, scale: 0.97, duration: 180 } }, [
        text({ text: `<b>${title}</b>`, fontSize: FontSize.Md }),
        scroll({ grow: 1, gap: Space.Xs }, [
            small(plan.map(planLine).join("\n")),
            small(`<b>${plan.length > 1 ? "They" : "It"} will be able to</b>\n${perms.length ? permissionLines(perms) : "Use the normal mod features only (no special permissions)."}`),
            unverified.length ? small(color(WARN, `${unverified.map(m => escape(m.name)).join(", ")} ${unverified.length > 1 ? "haven't" : "hasn't"} been checked by the admins. Mods run code on your PC; only continue if you trust the uploader.`)) : null,
            problems.length ? small(color(BAD, problems.map(escape).join("\n"))) : null,
            blocking.length ? small(color(BAD, `<b>Can't install, because it would break another mod:</b>\n${blocking.map(escape).join("\n")}`)) : null,
        ]),
        row({ style: Style.Row, gap: Space.Sm }, [
            key({ text: "<b>Install</b>", width: 20, height: Height.Sm, active: !blocking.length, disabled: blocking.length > 0, onClick: confirmInstall }),
            key({ text: "Cancel", width: 16, height: Height.Sm, onClick: () => confirming(null) }),
        ]),
    ]);
}

function installedRow(entry) {
    const info = () => storeInfo()[lower(entry.id)];
    const hasUpdate = () => !!info() && newer(info().latest, entry.version);
    const status = () => {
        if (working().has(lower(entry.id))) return color(MUTED, "installing…");
        const i = info();
        if (!i) return color(MUTED, "not in the store");
        if (!i.latest) return color(BAD, `not for ${escape(GAME)}`);
        return hasUpdate() ? color(WARN, `→ ${escape(i.latest.version)}`) : "";
    };
    return row({
        direction: "row", align: "center", gap: Space.Sm, height: Height.Md, paddingLeft: Space.Sm, paddingRight: Space.Xs,
        bg: "round", bgColor: "#ffffff0a", hover: { bgColor: "#ffffff1e" }, transition: { bgColor: 120 },
        onClick: () => { if (info()) selected(info()); },
    }, [
        text({ text: () => `<b>${escape(entry.name)}</b>  ${color(MUTED, escape(entry.version))}  ${status()}`, grow: 1, wrap: false, overflow: "ellipsis", fontSize: FontSize.Sm }),
        show(hasUpdate, () => key({ text: "Update", width: 13, height: Height.Xs + 0.4, fontSize: FontSize.Xs, active: true, onClick: () => prepare([entry.id], `Update ${escape(entry.name)}?`) })),
        key({ text: "Remove", width: 13, height: Height.Xs + 0.4, fontSize: FontSize.Xs, onClick: () => askUninstall(entry) }),
    ]);
}

function installedList() {
    return column({ grow: 1, gap: Space.Xs }, [
        text({
            text: () => {
                const n = fromStore().length;
                if (!n) return color(MUTED, "Nothing installed from the store yet.");
                const u = updates().length;
                return color(MUTED, `${n} from the store${u ? `, ${u} update${u > 1 ? "s" : ""}` : ", all up to date"}. Your own mods are in the middle list.`);
            },
            style: Style.Small,
        }),
        scroll({ grow: 1, gap: Space.Xxs }, [each(fromStore, installedRow, { key: m => `${m.id}@${m.version}` })]),
    ]);
}

function browseList() {
    return column({ grow: 1, gap: Space.Sm }, [
        row({ style: Style.Row }, [
            textInput({ value: query, placeholder: "Search mods…", label: "Search mods", grow: 1, submitText: "Search", onChange: () => search() }),
            select({ value: sort, options: SORTS, width: 26, onChange: v => { pulse.config.set("sort", v); search(); } }),
        ]),
        row({ style: Style.Row }, [
            text({ text: `Verified only  ${color(MUTED, `· Beat Saber ${escape(GAME)}`)}`, grow: 1, style: Style.Small }),
            toggle({ value: verifiedOnly, onChange: v => { pulse.config.set("verifiedOnly", v); search(); } }),
        ]),
        scroll({ grow: 1, gap: Space.Xs }, [
            each(mods, modRow, { key: "id" }),
            text({ text: () => loading() && mods().length === 0 ? "Loading…" : total() > mods().length ? `Showing ${mods().length} of ${total()}. Search to narrow it down.` : "",
                style: [Style.Small, Style.Faint, Style.Centered] }),
        ]),
    ]);
}

function render() {
    return row({ justify: "end", align: "stretch", grow: 1 }, [column({ width: WIDTH, padding: [1.2, 2, 2.4, 2], gap: Space.Sm }, [
        text({ text: "<i><b>Mod store</b></i>", fontSize: 3.6, textAlign: "center" }),
        show(() => removing() !== null, removePanel, () => show(() => confirming() !== null, confirmPanel, () => show(() => selected() && selected().id, details, () => column({ grow: 1, gap: Space.Sm }, [
            row({ style: Style.Row }, [
                segmented({ value: view, options: [
                    { value: "browse", label: "Browse" },
                    { value: "installed", label: "Installed" },
                ], onChange: v => { view(v); if (v === "installed") refreshInstalled(); } }),
                spacer(),
                show(() => updates().length > 0, () => key({ text: () => `Update all (${updates().length})`, width: 22, height: Height.Sm, fontSize: FontSize.Xs, onClick: prepareUpdates })),
            ]),
            show(() => view() === "browse", browseList, installedList),
        ])))),
        show(() => message() !== "", () => text({ text: () => message(), style: [Style.Small, Style.Centered], wrap: true })),
    ])]);
}

store.onChange(() => installed(store.installed()));
pulse.kit.slot("pulse.manager.left", render, {
    onOpen: () => {
        search();
        refreshInstalled();
    },
});
search();
refreshInstalled();
loadLikes();
