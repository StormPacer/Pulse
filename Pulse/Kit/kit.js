(function (native, host) {
    "use strict";

    let listener = null;
    let owner = null;
    let batchDepth = 0;
    const queue = new Set();

    function newScope(parent) {
        const scope = { children: [], cleanups: [], disposed: false, parent };
        if (parent) parent.children.push(scope);
        return scope;
    }

    function disposeScope(scope) {
        if (scope.disposed) return;
        scope.disposed = true;
        const parent = scope.parent;
        if (parent && !parent.disposed) {
            const i = parent.children.indexOf(scope);
            if (i >= 0) parent.children.splice(i, 1);
        }
        for (const child of scope.children.slice().reverse()) disposeScope(child);
        scope.children.length = 0;
        if (scope.sources) {
            for (const subs of scope.sources) subs.delete(scope);
            scope.sources.clear();
        }
        queue.delete(scope);
        for (let i = scope.cleanups.length - 1; i >= 0; i--) {
            try { scope.cleanups[i](); } catch (e) { console.error(`cleanup failed: ${e && e.message || e}`); }
        }
        scope.cleanups.length = 0;
    }

    function state(initial) {
        let value = initial;
        const subs = new Set();
        function write(next) {
            if (Object.is(next, value)) return value;
            value = next;
            for (const s of subs) queue.add(s);
            flush();
            return value;
        }
        function read(next) {
            if (arguments.length === 0) {
                if (listener) {
                    subs.add(listener);
                    listener.sources.add(subs);
                }
                return value;
            }
            return write(next);
        }
        read.set = write;
        read.update = fn => write(fn(value));
        read.peek = () => value;
        return read;
    }

    function effect(fn) {
        const scope = newScope(owner);
        scope.sources = new Set();
        scope.run = () => {
            for (const subs of scope.sources) subs.delete(scope);
            scope.sources.clear();
            for (const child of scope.children.slice().reverse()) disposeScope(child);
            scope.children.length = 0;
            for (let i = scope.cleanups.length - 1; i >= 0; i--) scope.cleanups[i]();
            scope.cleanups.length = 0;
            const prevListener = listener, prevOwner = owner;
            listener = scope;
            owner = scope;
            try { fn(); } finally { listener = prevListener; owner = prevOwner; }
        };
        scope.run();
        return () => disposeScope(scope);
    }

    function computed(fn) {
        const s = state(undefined);
        effect(() => s.set(fn()));
        const read = () => s();
        read.peek = s.peek;
        return read;
    }

    let flushing = false;
    function flush() {
        if (batchDepth > 0 || flushing) return;
        flushing = true;
        try {
            let guard = 0;
            while (queue.size > 0) {
                if (++guard > 100000) {
                    queue.clear();
                    throw new Error("UI update loop: an effect keeps changing state it depends on");
                }
                const next = queue.values().next().value;
                queue.delete(next);
                if (!next.disposed) next.run();
            }
        } finally {
            flushing = false;
        }
    }

    function batch(fn) {
        batchDepth++;
        try { return fn(); } finally { batchDepth--; flush(); }
    }

    function untrack(fn) {
        const prev = listener;
        listener = null;
        try { return fn(); } finally { listener = prev; }
    }

    function onCleanup(fn) {
        if (owner) owner.cleanups.push(fn);
    }

    function createRoot(fn, parent) {
        const scope = newScope(parent === undefined ? owner : parent);
        const prevOwner = owner, prevListener = listener;
        owner = scope;
        listener = null;
        try { return fn(() => disposeScope(scope)); } finally { owner = prevOwner; listener = prevListener; }
    }

    const EVENTS = { onClick: "click", onHover: "hover", onPress: "press", onDrag: "drag", onScroll: "scroll" };

    class Element {
        constructor(id, kind) {
            this.id = id;
            this.kind = kind;
            Object.freeze(this);
        }
        animate(props, options) {
            return new Promise(resolve => native.animate(this.id, props, options || {}, resolve));
        }
        set(key, value) {
            native.set(this.id, key, value);
            return this;
        }
        get alive() { return native.exists(this.id); }
    }

    const isElement = v => v instanceof Element;
    const isPlain = v => v !== null && typeof v === "object" && !Array.isArray(v) && !isElement(v);

    function describe(kind, props) {
        return props && typeof props.key === "string" ? `${kind} "${props.key}"` : kind;
    }

    function setProp(id, kind, props, key, value) {
        try {
            native.set(id, key, value);
        } catch (e) {
            throw new TypeError(`${describe(kind, props)}: ${e.message}`);
        }
    }

    function el(kind, props, children) {
        if (props === undefined || props === null) props = {};
        else if (Array.isArray(props) || isElement(props)) { children = props; props = {}; }
        else if (typeof props === "string" || typeof props === "number" || typeof props === "function") {
            if (kind === "text" || kind === "button" || kind === "primaryButton") props = { text: props };
            else { children = [props]; props = {}; }
        } else if (!isPlain(props)) throw new TypeError(`${kind}: expected a props object`);
        if (props.style !== undefined) props = Object.assign({}, ...[].concat(props.style).filter(Boolean), props, { style: undefined });

        const id = native.create(kind);
        const element = new Element(id, kind);
        onCleanup(() => native.remove(id));

        const statics = {};
        let hasStatics = false;
        for (const key of Object.keys(props)) {
            const value = props[key];
            if (value === undefined || key === "style" || key === "children" || key === "key") continue;
            if (key === "ref") {
                if (typeof value === "function") value(element);
                else if (value && typeof value === "object") value.current = element;
                else throw new TypeError(`${describe(kind, props)}: "ref" must be a ref() or a function`);
                continue;
            }
            if (EVENTS[key]) {
                if (typeof value !== "function") throw new TypeError(`${describe(kind, props)}: "${key}" must be a function`);
                native.on(id, EVENTS[key], arg => batch(() => value(arg, element)));
                continue;
            }
            if (typeof value === "function") {
                effect(() => setProp(id, kind, props, key, value()));
                continue;
            }
            statics[key] = value;
            hasStatics = true;
        }
        if (hasStatics) {
            try {
                for (const key of ["transition", "layoutTransition", "enter", "exit"])
                    if (key in statics) { native.set(id, key, statics[key]); delete statics[key]; }
                native.setMany(id, statics);
            } catch (e) {
                throw new TypeError(`${describe(kind, props)}: ${e.message}`);
            }
        }
        if (children === undefined) children = props.children;
        if (children !== undefined && children !== null) appendChildren(element, children);
        return element;
    }

    function appendChildren(parent, children) {
        for (const child of [].concat(children)) appendChild(parent, child);
    }

    function appendChild(parent, child) {
        if (child === null || child === undefined || child === false || child === true) return;
        if (Array.isArray(child)) return appendChildren(parent, child);
        if (isElement(child)) return native.insert(parent.id, child.id);
        if (typeof child === "string" || typeof child === "number") return native.insert(parent.id, el("text", String(child)).id);
        if (typeof child === "function") return native.insert(parent.id, dynamic(child).id);
        throw new TypeError(`${parent.kind}: can't use ${typeof child} as a child`);
    }

    function dynamic(render) {
        const frag = el("fragment");
        const home = owner;
        let scopeDispose = null;
        effect(() => {
            const result = render();
            untrack(() => {
                if (scopeDispose) scopeDispose();
                createRoot(dispose => {
                    scopeDispose = dispose;
                    if (typeof result === "string" || typeof result === "number") appendChild(frag, el("text", String(result)));
                    else appendChild(frag, result);
                }, home);
            });
        });
        onCleanup(() => scopeDispose && scopeDispose());
        return frag;
    }

    function show(when, render, fallback) {
        const frag = el("fragment");
        const home = owner;
        let current = null;
        let last;
        effect(() => {
            const value = typeof when === "function" ? when() : when;
            const key = typeof value === "boolean" || value === null || value === undefined ? !!value : value;
            if (Object.is(key, last)) return;
            last = key;
            untrack(() => {
                if (current) current();
                current = null;
                const fn = value ? render : fallback;
                if (!fn) return;
                createRoot(dispose => {
                    current = dispose;
                    appendChild(frag, fn(value));
                }, home);
            });
        });
        onCleanup(() => current && current());
        return frag;
    }

    function each(list, render, options) {
        const keyOf = options && options.key
            ? (typeof options.key === "function" ? options.key : item => item[options.key])
            : item => item;
        const frag = el("fragment");
        const home = owner;
        let entries = new Map();
        effect(() => {
            const items = typeof list === "function" ? list() : list;
            if (!Array.isArray(items)) throw new TypeError("each: the list must be an array (or a function returning one)");
            untrack(() => {
                const next = new Map();
                items.forEach((item, i) => {
                    const key = keyOf(item, i);
                    if (next.has(key)) throw new TypeError(`each: duplicate key ${JSON.stringify(key)}`);
                    let entry = entries.get(key);
                    if (entry) {
                        entry.index(i);
                        entries.delete(key);
                    } else {
                        entry = createRoot(dispose => {
                            const index = state(i);
                            const out = render(item, index);
                            const holder = el("fragment");
                            appendChild(holder, out);
                            return { dispose, holder, index };
                        }, home);
                    }
                    next.set(key, entry);
                });
                for (const old of entries.values()) old.dispose();
                for (const entry of next.values()) native.insert(frag.id, entry.holder.id);
                entries = next;
            });
        });
        onCleanup(() => { for (const e of entries.values()) e.dispose(); entries.clear(); });
        return frag;
    }

    function ref() {
        return { current: null };
    }

    const view = (props, children) => el("view", props, children);
    const column = (props, children) => el("view", withDefaults(props, { direction: "column" }), children);
    const row = (props, children) => el("view", withDefaults(props, { direction: "row", align: "center" }), children);
    const text = (props, children) => el("text", props, children);
    const image = (props, children) => el("image", props, children);
    const button = (props, children) => el("button", props, children);
    const primaryButton = (props, children) => el("primaryButton", props, children);
    const spacer = props => el("view", Object.assign({ grow: 1 }, props));
    const fragment = children => el("fragment", {}, children);

    function withDefaults(props, defaults) {
        if (props === undefined || props === null) return defaults;
        if (Array.isArray(props) || isElement(props) || typeof props === "string" || typeof props === "function") return props;
        return Object.assign({}, defaults, props);
    }
    const rowFn = (props, children) => (Array.isArray(props) || isElement(props)) ? el("view", { direction: "row", align: "center" }, props) : row(props, children);
    const columnFn = (props, children) => (Array.isArray(props) || isElement(props)) ? el("view", { direction: "column" }, props) : column(props, children);

    function animate(target, props, options) {
        const element = target && target.current !== undefined ? target.current : target;
        if (!isElement(element)) return Promise.reject(new TypeError("animate: expected an element or a ref to one"));
        return element.animate(props, options);
    }

    function lookup(key) {
        for (let s = owner; s; s = s.parent) if (s.context && key in s.context) return s.context[key];
        return undefined;
    }

    function mount(rootId, render) {
        return createRoot(dispose => {
            const root = new Element(rootId, "root");
            const overlay = el("view", { position: "absolute", left: 0, top: 0, right: 0, bottom: 0 });
            owner.context = { overlay };
            appendChild(root, untrack(render));
            native.insert(rootId, overlay.id);
            return dispose;
        }, null);
    }

    const theme = {
        accent: "#00b4ff",
        accentSoft: "#00b4ff40",
        accentText: "#7fd9ff",
        text: "#ffffff",
        muted: "#ffffffa0",
        faint: "#ffffff60",
        field: "#ffffff14",
        fieldHover: "#ffffff26",
        fieldActive: "#00b4ff30",
        border: "#ffffff40",
        danger: "#ff5c5c",
        fontSize: 3.2,
        small: 2.6,
        rowHeight: 6.2,
    };

    const Space = Object.freeze({ None: 0, Xxs: 0.4, Xs: 0.8, Sm: 1.2, Md: 1.6, Lg: 2.4, Xl: 3.2, Xxl: 4.8, Xxxl: 6.4 });
    const Size = Object.freeze({
        Xxxs: 12, Xxs: 16, Xs: 20, Sm: 28, Md: 40, Lg: 56, Xl: 72, Xxl: 90, Xxxl: 108, Max: 120,
        Full: "100%", Half: "50%", Third: "33.333%", TwoThirds: "66.667%", Quarter: "25%", Auto: "auto",
    });
    const FontSize = Object.freeze({ Xxs: 2, Xs: 2.3, Sm: 2.6, Md: 3.2, Lg: 3.6, Xl: 4.2, Xxl: 5, Xxxl: 6 });
    const Height = Object.freeze({ Xs: 3.6, Sm: 5.2, Md: 6.2, Lg: 7, Xl: 8.4 });
    const Color = Object.freeze({
        get Accent() { return theme.accent; }, get AccentSoft() { return theme.accentSoft; }, get AccentText() { return theme.accentText; },
        get Text() { return theme.text; }, get Muted() { return theme.muted; }, get Faint() { return theme.faint; },
        get Field() { return theme.field; }, get FieldHover() { return theme.fieldHover; }, get FieldActive() { return theme.fieldActive; },
        get Border() { return theme.border; }, get Danger() { return theme.danger; },
        Transparent: "#00000000", White: "#ffffff", Black: "#000000",
    });
    const Style = Object.freeze({
        Panel: Object.freeze({ bg: "panel", padding: Space.Lg, gap: Space.Sm }),
        Card: Object.freeze({ bg: "round", bgColor: theme.field, padding: Space.Md, gap: Space.Sm }),
        Outlined: Object.freeze({ bg: "stroke-big", padding: Space.Md, gap: Space.Xs }),
        ListItem: Object.freeze({ direction: "row", align: "center", gap: Space.Md, height: Height.Xl, paddingLeft: Space.Sm, paddingRight: Space.Sm,
            bg: "round", bgColor: "#ffffff0a", hover: { bgColor: "#ffffff1e" }, transition: { bgColor: 120 } }),
        Row: Object.freeze({ direction: "row", align: "center", gap: Space.Md }),
        Column: Object.freeze({ direction: "column", gap: Space.Sm }),
        Center: Object.freeze({ align: "center", justify: "center" }),
        Fill: Object.freeze({ grow: 1, shrink: 1 }),
        Title: Object.freeze({ fontSize: FontSize.Lg, bold: true, italic: true }),
        Heading: Object.freeze({ fontSize: FontSize.Md, bold: true }),
        Body: Object.freeze({ fontSize: FontSize.Md }),
        Small: Object.freeze({ fontSize: FontSize.Sm }),
        Caption: Object.freeze({ fontSize: FontSize.Xs, color: theme.muted }),
        Muted: Object.freeze({ color: theme.muted }),
        Faint: Object.freeze({ color: theme.faint }),
        Accent: Object.freeze({ color: theme.accentText }),
        Truncate: Object.freeze({ wrap: false, overflow: "ellipsis" }),
        Centered: Object.freeze({ textAlign: "center" }),
    });

    const plain = v => String(v ?? "").replace(/</g, "<\u200b");
    const read = v => typeof v === "function" ? v() : v;
    const isState = v => typeof v === "function";
    const model = (v, fallback) => isState(v) ? v : state(v === undefined ? fallback : v);
    const clamp = (v, min, max) => Math.min(max, Math.max(min, v));
    const decimals = step => { const s = String(step); return s.includes(".") ? s.length - s.indexOf(".") - 1 : 0; };
    const snap = (v, min, max, step) => {
        if (step > 0) v = min + Math.round((v - min) / step) * step;
        return +clamp(v, min, max).toFixed(decimals(step || 1) + 2);
    };
    const pick = (props, keys) => { const o = {}; for (const k of keys) if (props[k] !== undefined) o[k] = props[k]; return o; };
    const BOX = ["width", "height", "minWidth", "maxWidth", "grow", "shrink", "margin", "marginTop", "marginBottom", "marginLeft", "marginRight", "alignSelf", "key"];

    function key(props) {
        const disabled = () => props.disabled !== undefined && !!read(props.disabled);
        let self = null;
        self = el("view", Object.assign({
            direction: "row", align: "center", justify: "center", shrink: 0,
            bg: "round", bgColor: () => disabled() ? "#ffffff08" : read(props.active) ? theme.accentSoft : theme.field,
            hover: { bgColor: theme.fieldHover }, transition: { bgColor: 100, scale: 70 },
            onPress: p => self && native.set(self.id, "scale", p.down && !disabled() ? 0.92 : 1),
            onClick: () => !disabled() && props.onClick && props.onClick(),
        }, pick(props, BOX.concat(["padding", "paddingX"]))), [
            el("text", { text: props.text, fontSize: props.fontSize ?? theme.fontSize, textAlign: "center", wrap: false,
                color: () => disabled() ? theme.faint : theme.text }),
        ]);
        return self;
    }

    let activeKeyboard = null;
    const TEXT_ROWS = ["1234567890", "qwertyuiop", "asdfghjkl", "zxcvbnm,.-"];
    const NUMBER_ROWS = ["789", "456", "123", "-0."];

    function openKeyboard(options) {
        if (activeKeyboard) activeKeyboard.commit();
        const buffer = state(String(options.value ?? ""));
        const upper = state(false);
        const numeric = options.mode === "number";
        let finished = false;
        const session = {
            buffer,
            commit() { finish(buffer.peek()); },
            cancel() { finish(null); },
        };
        function finish(result) {
            if (finished) return;
            finished = true;
            if (activeKeyboard === session) activeKeyboard = null;
            try { options.onDone && options.onDone(result); } finally { panel.close(); }
        }
        const typeChar = ch => {
            const next = buffer.peek() + (upper.peek() ? ch.toUpperCase() : ch);
            if (options.maxLength && Array.from(next).length > options.maxLength) return;
            buffer(next);
            options.onInput && options.onInput(next);
        };
        const set = v => { buffer(v); options.onInput && options.onInput(v); };
        const backspace = () => set(Array.from(buffer.peek()).slice(0, -1).join(""));
        const K = numeric ? { w: 11, h: 7.5 } : { w: 8, h: 7 };
        const rows = numeric ? NUMBER_ROWS : TEXT_ROWS;
        const keyFor = ch => key({ text: numeric ? ch : () => (upper() ? ch.toUpperCase() : ch), width: K.w, height: K.h, onClick: () => typeChar(ch) });
        const width = numeric ? 46 : 98;

        const panel = host.floating({
            key: "keyboard", shared: true,
            width, height: numeric ? 58 : 60,
            position: [0, 0.95, 1.25], rotation: [38, 0, 0],
            onClose: () => finish(buffer.peek()),
            render: () => el("view", {
                padding: [1.5, 2.5, 2.5, 2.5], gap: 1.2, align: "center", bg: "panel",
                enter: { opacity: 0, scale: 0.94, duration: 200, easing: "outBack" },
            }, [
                el("view", { direction: "row", align: "center", alignSelf: "stretch", height: 5.5, gap: 1, paddingX: 1.5,
                    bg: "round", bgColor: "#ffffff0c", hover: { bgColor: "#ffffff1c" }, transition: 100, dragWindow: true }, [
                    el("text", { text: `<i>${plain(options.title || (numeric ? "Number" : "Keyboard"))}</i>`, fontSize: 2.8, color: theme.muted, grow: 1, wrap: false, overflow: "ellipsis" }),
                    el("text", { text: "hold to move", fontSize: 2.2, color: theme.faint }),
                    key({ text: "X", width: 5.5, height: 4.5, fontSize: 2.6, onClick: () => session.cancel() }),
                ]),
                el("view", { direction: "row", align: "center", alignSelf: "stretch", height: 7.5, paddingX: 2, bg: "round", bgColor: theme.fieldActive }, [
                    el("text", { text: () => options.password ? "*".repeat(Array.from(buffer()).length) : plain(buffer()),
                        fontSize: 3.6, wrap: false, overflow: "ellipsis", shrink: 1 }),
                    el("view", { width: 0.4, height: 4.5, marginLeft: 0.4, bg: "fill", bgColor: theme.accent, ref: caret => {
                        caret.animate({ opacity: 0.1 }, { duration: 530, easing: "inOutQuad", repeat: true, yoyo: true });
                    } }),
                ]),
                ...rows.map(chars => el("view", { direction: "row", gap: 1 }, Array.from(chars).map(keyFor))),
                el("view", { direction: "row", gap: 1 }, numeric ? [
                    key({ text: "Back", width: 17, height: K.h, onClick: backspace }),
                    key({ text: "OK", width: 17, height: K.h, active: true, onClick: () => session.commit() }),
                ] : [
                    key({ text: () => upper() ? "ABC" : "abc", width: 12, height: K.h, active: upper, onClick: () => upper(!upper.peek()) }),
                    key({ text: "Space", width: 33, height: K.h, onClick: () => typeChar(" ") }),
                    key({ text: "Back", width: 12, height: K.h, onClick: backspace }),
                    key({ text: "Clear", width: 12, height: K.h, onClick: () => set("") }),
                    key({ text: options.submitText || "OK", width: 15, height: K.h, active: true, onClick: () => session.commit() }),
                ]),
            ]),
        });
        activeKeyboard = session;
        return session;
    }

    function fieldBox(props, active, children, onClick) {
        return el("view", Object.assign({
            direction: "row", align: "center", gap: 1, height: props.height ?? theme.rowHeight, paddingX: 1.8,
            bg: "round", bgColor: () => read(active) ? theme.fieldActive : theme.field,
            hover: { bgColor: theme.fieldHover }, transition: { bgColor: 120 },
            interactable: () => !read(props.disabled),
            opacity: () => read(props.disabled) ? 0.45 : 1,
            onClick: () => !read(props.disabled) && onClick(),
        }, pick(props, BOX)), children);
    }

    function textInput(props) {
        const value = model(props.value, "");
        const editing = state(false);
        const live = state(null);
        const shown = () => live() !== null ? live() : value();
        let session = null;
        onCleanup(() => session && session.commit());
        return fieldBox(props, editing, [
            el("text", {
                text: () => {
                    const v = shown();
                    if (!v) return `<color=${theme.faint}><i>${plain(props.placeholder ?? "")}</i></color>`;
                    return props.password ? "*".repeat(Array.from(v).length) : plain(v);
                },
                fontSize: props.fontSize ?? theme.fontSize, grow: 1, shrink: 1, wrap: false, overflow: "ellipsis",
            }),
            show(editing, () => el("view", { width: 0.35, height: 3.6, bg: "fill", bgColor: theme.accent, shrink: 0,
                ref: c => c.animate({ opacity: 0.1 }, { duration: 530, easing: "inOutQuad", repeat: true, yoyo: true }) })),
        ], () => {
            editing(true);
            live(value.peek());
            session = openKeyboard({
                value: value.peek(), title: props.label || props.placeholder, password: props.password,
                maxLength: props.maxLength, submitText: props.submitText,
                onInput: v => { live(v); props.onInput && props.onInput(v); },
                onDone: result => batch(() => {
                    session = null;
                    editing(false);
                    live(null);
                    if (result === null || result === value.peek()) return;
                    value(result);
                    props.onChange && props.onChange(result);
                }),
            });
        });
    }

    function numberInput(props) {
        const min = props.min ?? -Infinity, max = props.max ?? Infinity, step = props.step ?? 1;
        const value = model(props.value, Number.isFinite(min) ? min : 0);
        const format = props.format || (v => v.toFixed(decimals(step)));
        const editing = state(false);
        const commit = v => {
            const next = snap(v, min, max, step);
            if (next === value.peek()) return;
            value(next);
            props.onChange && props.onChange(next);
        };
        return el("view", Object.assign({ direction: "row", align: "center", gap: 0.8, shrink: 0 }, pick(props, BOX)), [
            key({ text: "‹", width: 5.5, height: props.height ?? theme.rowHeight, disabled: () => value() <= min, onClick: () => commit(value.peek() - step) }),
            fieldBox({ grow: 1, width: props.valueWidth ?? 16, height: props.height }, editing, [
                el("text", { text: () => format(value()), fontSize: theme.fontSize, grow: 1, textAlign: "center", wrap: false, overflow: "ellipsis" }),
            ], () => {
                editing(true);
                openKeyboard({
                    mode: "number", value: String(value.peek()), title: props.label || "Number",
                    onDone: result => {
                        editing(false);
                        if (result === null || result.trim() === "") return;
                        const n = Number(result);
                        if (Number.isFinite(n)) commit(n);
                    },
                });
            }),
            key({ text: "›", width: 5.5, height: props.height ?? theme.rowHeight, disabled: () => value() >= max, onClick: () => commit(value.peek() + step) }),
        ]);
    }

    function range(props) {
        const min = props.min ?? 0, max = props.max ?? 1, step = props.step ?? 0;
        const value = model(props.value, min);
        const format = props.format || (v => v.toFixed(decimals(step || 0.01)));
        const fraction = () => (max > min ? (value() - min) / (max - min) : 0);
        const dragging = state(false);
        const set = (v, done) => {
            const next = snap(v, min, max, step);
            if (next !== value.peek()) { value(next); props.onInput && props.onInput(next); }
            if (done) props.onChange && props.onChange(value.peek());
        };
        const fromX = x => min + clamp(x, 0, 1) * (max - min);
        const nudge = d => set(value.peek() + d * (step || (max - min) / 20), true);
        return el("view", Object.assign({ direction: "row", align: "center", gap: 0.8, shrink: 0, width: props.width ?? 34 }, pick(props, BOX)), [
            key({ text: "‹", width: 4.5, height: theme.rowHeight, disabled: () => value() <= min, onClick: () => nudge(-1) }),
            el("view", {
                grow: 1, height: theme.rowHeight, bg: "round", bgColor: () => dragging() ? theme.fieldHover : theme.field,
                hover: { bgColor: theme.fieldHover }, transition: { bgColor: 120 }, clip: true,
                onPress: p => { if (p.down) { dragging(true); set(fromX(p.x), false); } else { dragging(false); set(value.peek(), true); } },
                onDrag: p => set(fromX(p.x), false),
            }, [
                el("view", { position: "absolute", left: 0, top: 0, bottom: 0, bg: "round", bgColor: theme.accentSoft,
                    width: () => `${(fraction() * 100).toFixed(2)}%`, transition: { width: { duration: 90, easing: "outQuad" } } }, [
                    el("view", { position: "absolute", right: -0.4, top: 0.6, bottom: 0.6, width: 0.8, bg: "round", bgColor: theme.text }),
                ]),
                el("text", { text: () => format(value()), fontSize: theme.fontSize, position: "absolute", left: 0, right: 0, top: 0, bottom: 0,
                    textAlign: "center", wrap: false }),
            ]),
            key({ text: "›", width: 4.5, height: theme.rowHeight, disabled: () => value() >= max, onClick: () => nudge(1) }),
        ]);
    }

    function toggle(props) {
        const value = model(props.value, false);
        const flip = () => { if (read(props.disabled)) return; const v = !value.peek(); value(v); props.onChange && props.onChange(v); };
        return el("view", Object.assign({
            width: 12, height: 5.6, shrink: 0, bg: "round", padding: 0.7,
            bgColor: () => value() ? theme.accent : "#ffffff30", hover: { scale: 1.04 },
            transition: { bgColor: 160, scale: 100 }, opacity: () => read(props.disabled) ? 0.45 : 1,
            onClick: flip,
        }, pick(props, BOX)), [
            el("view", { width: 4.2, height: 4.2, bg: "round", bgColor: () => value() ? "#ffffff" : "#ffffffd0",
                translateX: () => value() ? 6.4 : 0, transition: { translateX: { duration: 180, easing: "outBack" }, bgColor: 160 } }),
        ]);
    }

    function checkbox(props) {
        const value = model(props.value, false);
        const flip = () => { if (read(props.disabled)) return; const v = !value.peek(); value(v); props.onChange && props.onChange(v); };
        return el("view", Object.assign({ direction: "row", align: "center", gap: 1.5, onClick: flip, opacity: () => read(props.disabled) ? 0.45 : 1,
            hover: { scale: 1.02 }, transition: { scale: 100 } }, pick(props, BOX)), [
            el("view", { width: 5, height: 5, shrink: 0, bg: "stroke", bgColor: () => value() ? theme.accent : theme.border,
                transition: { bgColor: 140 }, justify: "center", align: "center" }, [
                el("view", { width: 2.8, height: 2.8, bg: "round", bgColor: theme.accent,
                    scale: () => value() ? 1 : 0, transition: { scale: { duration: 180, easing: "outBack" } } }),
            ]),
            props.label !== undefined ? el("text", { text: props.label, fontSize: theme.fontSize, italic: true, wrap: false }) : null,
        ]);
    }

    const normalize = options => (read(options) || []).map(o => (o !== null && typeof o === "object" ? { value: o.value, label: o.label ?? String(o.value) } : { value: o, label: String(o) }));

    function radio(props) {
        const value = model(props.value, undefined);
        const choose = v => { if (read(props.disabled) || v === value.peek()) return; value(v); props.onChange && props.onChange(v); };
        return el("view", Object.assign({ direction: props.direction ?? "column", gap: props.direction === "row" ? 3 : 1 }, pick(props, BOX)),
            normalize(props.options).map(o => el("view", { direction: "row", align: "center", gap: 1.5, onClick: () => choose(o.value),
                hover: { scale: 1.02 }, transition: { scale: 100 } }, [
                el("view", { width: 5, height: 5, shrink: 0, bg: "stroke", justify: "center", align: "center",
                    bgColor: () => value() === o.value ? theme.accent : theme.border, transition: { bgColor: 140 } }, [
                    el("view", { width: 2.6, height: 2.6, bg: "round", bgColor: theme.accent,
                        scale: () => value() === o.value ? 1 : 0, transition: { scale: { duration: 180, easing: "outBack" } } }),
                ]),
                el("text", { text: o.label, fontSize: theme.fontSize, italic: true, wrap: false,
                    color: () => value() === o.value ? theme.text : theme.muted, transition: { color: 140 } }),
            ])));
    }

    function segmented(props) {
        const value = model(props.value, undefined);
        const choose = v => { if (v === value.peek()) return; value(v); props.onChange && props.onChange(v); };
        return el("view", Object.assign({ direction: "row", height: props.height ?? 6.5, gap: 0.6, padding: 0.6, bg: "round", bgColor: "#00000040" }, pick(props, BOX)),
            normalize(props.options).map(o => el("view", {
                grow: 1, justify: "center", align: "center", paddingX: 2, bg: "round",
                bgColor: () => value() === o.value ? theme.accent : "#ffffff00", hover: { bgColor: theme.fieldHover },
                transition: { bgColor: 160 }, onClick: () => choose(o.value),
            }, [el("text", { text: `<i>${plain(o.label)}</i>`, fontSize: theme.fontSize, wrap: false, color: () => value() === o.value ? "#ffffff" : theme.muted })])));
    }

    function select(props) {
        const value = model(props.value, undefined);
        const open = state(false);
        const overlay = lookup("overlay");
        const options = () => normalize(props.options);
        const label = () => { const o = options().find(x => x.value === value()); return o ? o.label : null; };
        let field;
        field = fieldBox(Object.assign({ width: 30 }, props), open, [
            el("text", { text: () => label() !== null ? plain(label()) : `<color=${theme.faint}><i>${plain(props.placeholder ?? "Choose")}</i></color>`,
                fontSize: theme.fontSize, grow: 1, shrink: 1, wrap: false, overflow: "ellipsis", textAlign: props.align ?? "left" }),
            el("text", { text: "›", fontSize: 4, rotate: () => open() ? -90 : 90, transition: { rotate: { duration: 180, easing: "outCubic" } }, shrink: 0 }),
        ], () => overlay && open(!open.peek()));
        if (overlay) appendChild(overlay, show(open, () => {
            const r = native.rect(field.id) || { x: 0, y: 0, width: 30, height: theme.rowHeight, rootHeight: 100 };
            const rowH = 5.6;
            const visible = Math.min(options().length, props.maxVisible ?? 7);
            const listH = visible * rowH + 1.2;
            const below = r.y + r.height + listH + 1 <= r.rootHeight;
            const top = below ? r.y + r.height + 0.6 : Math.max(0, r.y - listH - 0.6);
            const choose = v => { open(false); if (v === value.peek()) return; value(v); props.onChange && props.onChange(v); };
            return el("view", { position: "absolute", left: 0, top: 0, right: 0, bottom: 0, onClick: () => open(false) }, [
                el("view", {
                    position: "absolute", left: r.x, top, width: Math.max(r.width, props.listWidth ?? 0), height: listH,
                    bg: "panel", padding: 0.6, onClick: () => {},
                    enter: { opacity: 0, translateY: below ? -2 : 2, duration: 160 }, exit: { opacity: 0, duration: 110 },
                }, [
                    el("scroll", { grow: 1, gap: 0 }, options().map(o => el("view", {
                        direction: "row", align: "center", height: rowH, paddingX: 1.5, bg: "round",
                        bgColor: o.value === value.peek() ? theme.accentSoft : "#ffffff00", hover: { bgColor: theme.fieldHover }, transition: { bgColor: 90 },
                        onClick: () => choose(o.value),
                    }, [el("text", { text: plain(o.label), fontSize: theme.fontSize, wrap: false, overflow: "ellipsis", grow: 1,
                        color: o.value === value.peek() ? theme.accentText : theme.text })]))),
                ]),
            ]);
        }));
        return field;
    }

    const OUTER = BOX.concat(["minHeight", "maxHeight", "position", "left", "top", "right", "bottom", "hidden", "visible", "enter", "exit", "opacity"]);
    function scroll(props, children) {
        if (Array.isArray(props) || isElement(props)) { children = props; props = {}; }
        props = Object.assign({}, props);
        const { onEndReached, threshold = 25, arrows = true } = props;
        delete props.onEndReached; delete props.threshold; delete props.arrows;
        let firedFor = -1;
        const pos = state({ offset: 0, max: 0, viewport: 0 });
        const userScroll = props.onScroll;
        const onScroll = s => {
            if (arrows) pos(s);
            userScroll && userScroll(s);
            if (onEndReached && s.remaining <= threshold && firedFor !== s.content) { firedFor = s.content; onEndReached(s); }
        };
        if (!arrows) return el("scroll", Object.assign(props, { onScroll }), children);

        const outer = pick(props, OUTER);
        for (const k of OUTER) delete props[k];
        let view = null;
        const page = dir => {
            const p = pos.peek();
            const to = clamp(p.offset + dir * Math.max(8, p.viewport * 0.8), 0, p.max);
            if (view && to !== p.offset) native.set(view.id, "scrollTo", { offset: to, animated: true });
        };
        const arrow = dir => {
            const can = () => { const p = pos(); return dir < 0 ? p.offset > 0.5 : p.offset < p.max - 0.5; };
            let self = null;
            self = el("view", {
                height: 3.6, width: 20, alignSelf: "center", shrink: 0, justify: "center", align: "center",
                bg: "round", bgColor: () => can() ? "#ffffff24" : "#ffffff08", hover: { bgColor: theme.fieldHover },
                transition: { bgColor: 120, scale: 70 },
                onPress: p => self && native.set(self.id, "scale", p.down && can() ? 0.92 : 1),
                onClick: () => can() && page(dir),
            }, [el("text", { text: "›", fontSize: 4.6, bold: true, rotate: dir < 0 ? -90 : 90, color: () => can() ? theme.text : theme.faint })]);
            return self;
        };
        props.grow = 1; props.onScroll = onScroll;
        const userRef = props.ref;
        props.ref = e => { view = e; if (typeof userRef === "function") userRef(e); else if (userRef) userRef.current = e; };
        return el("view", Object.assign({ direction: "column", gap: 0.6 }, outer), [
            arrow(-1), el("scroll", props, children), arrow(1),
        ]);
    }

    function stepper(props) {
        const value = model(props.value, undefined);
        const list = () => normalize(props.options);
        const format = props.format;
        const at = () => list().findIndex(o => o.value === value());
        const step = d => {
            const all = list();
            const next = all[clamp(Math.max(0, at()) + d, 0, all.length - 1)];
            if (!next || next.value === value.peek()) return;
            value(next.value);
            props.onChange && props.onChange(next.value);
        };
        return el("view", Object.assign({ direction: "row", align: "center", gap: 0.8, shrink: 0 }, pick(props, BOX.filter(k => k !== "width"))), [
            key({ text: "‹", width: 5, height: props.height ?? theme.rowHeight, disabled: () => at() <= 0, onClick: () => step(-1) }),
            el("text", { text: () => { const o = list()[at()]; return format ? format(value()) : o ? plain(o.label) : ""; },
                width: props.width ?? 18, textAlign: "center", fontSize: theme.fontSize, wrap: false, overflow: "ellipsis" }),
            key({ text: "›", width: 5, height: props.height ?? theme.rowHeight, disabled: () => at() >= list().length - 1, onClick: () => step(1) }),
        ]);
    }

    function formRow(props, control) {
        if (typeof props === "string") props = { label: props };
        return el("view", Object.assign({ direction: "row", align: "center", gap: 2, minHeight: theme.rowHeight }, pick(props, BOX)), [
            el("view", { grow: 1, shrink: 1, gap: 0.2 }, [
                el("text", { text: props.label, fontSize: theme.fontSize, italic: true, wrap: false, overflow: "ellipsis" }),
                props.hint ? el("text", { text: props.hint, fontSize: theme.small, color: theme.faint, wrap: false, overflow: "ellipsis" }) : null,
            ]),
            control,
        ]);
    }

    function section(props, children) {
        if (typeof props === "string") props = { title: props };
        return el("view", Object.assign({ gap: 0.8, padding: [1.2, 2.5, 2, 2.5], bg: "stroke-big", bgColor: props.color ?? "#ffffff50" }, pick(props, BOX)), [
            props.title ? el("text", { text: `<u>${plain(props.title)}</u>`, fontSize: 3, textAlign: "center", bold: true, marginBottom: 0.4 }) : null,
            el("view", { gap: 0.6 }, children),
        ]);
    }

    class SectionBuilder {
        constructor() { this._title = null; this._color = null; this._rows = []; }
        setTitle(title) { this._title = title; return this; }
        setColor(color) { this._color = color; return this; }
        addRow(label, control, hint) { this._rows.push(() => formRow({ label, hint }, typeof control === "function" && !isElement(control) ? control() : control)); return this; }
        addText(text, props) { this._rows.push(() => el("text", Object.assign({ text, fontSize: theme.small, color: theme.muted, wrap: true }, props))); return this; }
        addField(name, value, inline) { this._rows.push({ field: { name, value, inline: !!inline } }); return this; }
        addToggle(label, props) { return this.addRow(label, () => toggle(props), props.hint); }
        addCheckbox(label, props) { this._rows.push(() => checkbox(Object.assign({ label }, props))); return this; }
        addSelect(label, props) { return this.addRow(label, () => select(Object.assign({ width: 30 }, props)), props.hint); }
        addRange(label, props) { return this.addRow(label, () => range(props), props.hint); }
        addNumber(label, props) { return this.addRow(label, () => numberInput(props), props.hint); }
        addInput(label, props) { return this.addRow(label, () => textInput(Object.assign({ width: 34 }, props)), props.hint); }
        addRadio(label, props) { return this.addRow(label, () => radio(Object.assign({ direction: "row" }, props)), props.hint); }
        addButtons(...buttons) {
            this._rows.push(() => el("view", { direction: "row", gap: 1.5, justify: "center", marginTop: 0.6 },
                buttons.flat().map(b => (b.primary ? primaryButton : button)({ text: b.text, onClick: b.onClick, interactable: b.disabled ? () => !read(b.disabled) : undefined }))));
            return this;
        }
        addElement(element) { this._rows.push(() => element); return this; }
        build() {
            const out = [];
            let inline = [];
            const flush = () => { if (inline.length) { out.push(el("view", { direction: "row", gap: 3 }, inline.map(fieldView))); inline = []; } };
            for (const r of this._rows) {
                if (r.field) { if (r.field.inline && inline.length < 3) { inline.push(r.field); continue; } flush(); if (r.field.inline) { inline.push(r.field); continue; } out.push(fieldView(r.field)); continue; }
                flush();
                out.push(r());
            }
            flush();
            return section({ title: this._title, color: this._color ?? undefined }, out);
        }
    }
    function fieldView(f) {
        return el("view", { grow: f.inline ? 1 : 0, gap: 0.2 }, [
            el("text", { text: `<b>${plain(f.name)}</b>`, fontSize: theme.small, color: theme.muted, wrap: false, overflow: "ellipsis" }),
            el("text", { text: f.value, fontSize: theme.fontSize, wrap: true }),
        ]);
    }

    class PanelBuilder {
        constructor() { this._title = null; this._description = null; this._color = null; this._columns = 1; this._sections = []; this._footer = null; this._thumbnail = null; }
        setTitle(title) { this._title = title; return this; }
        setDescription(text) { this._description = text; return this; }
        setColor(color) { this._color = color; return this; }
        setThumbnail(src) { this._thumbnail = src; return this; }
        setColumns(n) { this._columns = Math.max(1, n | 0); return this; }
        setFooter(text) { this._footer = text; return this; }
        addSection(section) {
            const b = typeof section === "function" ? section(new SectionBuilder()) : section;
            this._sections.push(b);
            return this;
        }
        addField(name, value, inline) { this._loose().addField(name, value, inline); return this; }
        addFields(...fields) { for (const f of fields.flat()) this.addField(f.name, f.value, f.inline); return this; }
        _loose() { const last = this._sections[this._sections.length - 1]; if (last && last._loose) return last; const s = new SectionBuilder(); s._loose = true; this._sections.push(s); return s; }
        build(props) {
            const cols = Array.from({ length: this._columns }, () => []);
            this._sections.forEach((s, i) => cols[i % this._columns].push(s.build()));
            return el("view", Object.assign({ gap: 1.2 }, props), [
                this._title || this._thumbnail ? el("view", { direction: "row", align: "center", gap: 2 }, [
                    this._thumbnail ? el("image", { src: this._thumbnail, width: 8, height: 8 }) : null,
                    el("view", { grow: 1, gap: 0.3 }, [
                        this._title ? el("text", { text: `<i><b>${plain(this._title)}</b></i>`, fontSize: 4.4, color: this._color ?? theme.text }) : null,
                        this._description ? el("text", { text: this._description, fontSize: theme.small, color: theme.muted, wrap: true }) : null,
                    ]),
                ]) : null,
                el("view", { direction: "row", gap: 1.5, align: "start" }, cols.map(c => el("view", { grow: 1, gap: 1.2, width: 0 }, c))),
                this._footer ? el("text", { text: this._footer, fontSize: theme.small, color: theme.faint, textAlign: "center" }) : null,
            ]);
        }
    }

    return Object.freeze({
        state, computed, effect, batch, untrack, onCleanup, createRoot,
        el, view, row: rowFn, column: columnFn, text, image, button, primaryButton, spacer, fragment, scroll,
        show, each, ref, animate, lookup,
        textInput, numberInput, range, toggle, checkbox, radio, segmented, select, stepper, key, openKeyboard,
        formRow, section, PanelBuilder, SectionBuilder,
        theme, Space, Size, FontSize, Height, Color, Style, easings: native.easings(),
        __mount: mount,
    });
})
