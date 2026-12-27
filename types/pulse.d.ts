type PulseColor = string | { r: number; g: number; b: number; a?: number };
interface PulseVector3 { x: number; y: number; z: number }
type PulseHand = "left" | "right";
type PulseJson = null | boolean | number | string | PulseJson[] | { [key: string]: PulseJson };

declare const console: {
    log(...values: any[]): void;
    info(...values: any[]): void;
    debug(...values: any[]): void;
    warn(...values: any[]): void;
    error(...values: any[]): void;
};

declare function setTimeout(fn: (...args: any[]) => void, ms?: number, ...args: any[]): number;
declare function setInterval(fn: (...args: any[]) => void, ms?: number, ...args: any[]): number;
declare function clearTimeout(id: number | undefined): void;
declare function clearInterval(id: number | undefined): void;

declare function require(path: string): any;
declare const module: { exports: any; id: string };
declare let exports: any;
declare const __filename: string;
declare const __dirname: string;

interface PulseSongInfo {
    name: string; subName: string; author: string; mappers: string[]; levelId: string;
    difficulty: "Easy" | "Normal" | "Hard" | "Expert" | "ExpertPlus" | string;
    characteristic: string; bpm: number; duration: number; [key: string]: any;
}
interface PulseNote {
    id: number; type: "note" | "bomb" | "chainHead" | "chainLink"; color: string; direction: string;
    line: number; layer: number; time: number; position: PulseVector3;
}
interface PulseEventMap {
    "scripts.loaded": { loaded: number; failed: number; skipped: { id: string; reason: string }[]; durationMs: number; reload: boolean; reason: string };
    "scripts.error": { mod: string; script: string; phase: "load" | "event" | "timer" | "ui" | "patch" | "unload"; event: string | null; message: string; line: number | null; column: number | null; stack: string | null };
    "game.sceneChanged": { scene: string; previousScene: string };
    "game.update": { deltaTime: number; time: number };
    "song.loaded": { song: PulseSongInfo; time: number };
    "song.started": { song: PulseSongInfo; time: number };
    "song.paused": { time: number };
    "song.resumed": { time: number };
    "song.ended": { levelType: string; song: PulseSongInfo; result: "cleared" | "failed" | "quit" | string; score: number; rawScore: number; maxCombo: number; fullCombo: boolean; health: number; endTime: number; goodCuts: number; badCuts: number; missed: number };
    "note.spawned": { note: PulseNote };
    "note.missed": { note: PulseNote };
    "note.cut": { note: PulseNote; saber: PulseHand | string; good: boolean; speedOK: boolean; directionOK: boolean; saberTypeOK: boolean; wasCutTooSoon: boolean; saberSpeed: number; timeDeviation: number; directionDeviation: number; distanceToCenter: number; cutPoint: PulseVector3; [key: string]: any };
    "note.scored": { note: PulseNote; kind: string; score: number; maxScore: number; multiplier: number };
    "note.destroyed": { note: PulseNote; reason: "cut" | "missed" | "dissolved" };
    "obstacle.spawned": any; "obstacle.destroyed": any; "obstacle.entered": any; "obstacle.exited": any;
    "player.comboChanged": { combo: number; previous: number; maxCombo: number };
    "player.healthChanged": { health: number; time: number };
    "player.failed": { noFail: boolean; time: number; song: PulseSongInfo };
    "SongCore.songsLoaded": { count: number };
}

interface PulseGameApi {
    isPlaying(): boolean;
    isPaused(): boolean;
    isInGameplay(): boolean;
    getSceneName(): string;
}
interface PulseSongApi {
    getName(): string | null; getSubName(): string | null; getAuthor(): string | null;
    getMapper(): string | null;
    getMappers(): string[] | null; getBpm(): number | null; getLevelId(): string | null;
    getDifficulty(): string | null;
    getCharacteristic(): string | null;
    getDuration(): number | null;
    getTime(): number | null;
}
interface PulsePlayerApi {
    getHealth(): number | null;
    changeHealth(delta: number): boolean;
    getCombo(): number | null; getMaxCombo(): number | null;
    getScore(): number | null;
    getRawScore(): number | null;
    getMaxScore(): number | null;
    getAccuracy(): number | null;
    getHeadPosition(): PulseVector3 | null;
}
interface PulseSabersApi {
    getPosition(hand: PulseHand): PulseVector3 | null;
    getTipPosition(hand: PulseHand): PulseVector3 | null;
    getDirection(hand: PulseHand): PulseVector3 | null;
    getSpeed(hand: PulseHand): number | null;
    isTouchingWall(hand: PulseHand): boolean | null;
    getColor(hand: PulseHand): { r: number; g: number; b: number; a: number } | null;
    setColor(hand: PulseHand, color: PulseColor): boolean;
    isVisible(hand: PulseHand): boolean | null;
    setVisible(hand: PulseHand, visible: boolean): boolean;
}
interface PulseNotesApi {
    getStats(): { spawned: number; goodCuts: number; badCuts: number; missed: number; bombsHit: number } | null;
}
interface PulseObstaclesApi {
    isPlayerInside(): boolean | null;
    getActiveCount(): number | null;
}
interface PulseGameplayApi {
    getModifiers(): {
        noFail: boolean; instaFail: boolean; failOnSaberClash: boolean; energyType: "bar" | "battery";
        obstacles: "all" | "fullHeightOnly" | "none"; noBombs: boolean; fastNotes: boolean; strictAngles: boolean;
        disappearingArrows: boolean; ghostNotes: boolean; noArrows: boolean; smallCubes: boolean; proMode: boolean;
        zenMode: boolean; songSpeed: "normal" | "faster" | "slower" | "superFast"; songSpeedMultiplier: number;
    } | null;
    isNoFailEnabled(): boolean | null;
    getSongSpeed(): number | null;
    getPlayerSettings(): {
        leftHanded: boolean; playerHeight: number; automaticPlayerHeight: boolean; reduceDebris: boolean;
        noTextsAndHuds: boolean; noFailEffects: boolean; advancedHud: boolean; saberTrailIntensity: number;
    } | null;
    pause(): boolean;
    disableScoreSubmission(reason: string): boolean;
}
interface PulseEffectsApi {
    flyingText(text: string, options?: {
         position?: PulseVector3;
         target?: PulseVector3;
         color?: PulseColor;
         duration?: number;
         size?: number;
        shake?: boolean;
    }): boolean;
    getActiveCount(): number;
}

interface PulsePatchCall {
     readonly method: string;
    readonly kind: "before" | "after" | "replace";
    readonly instance: any;
    readonly args: any[];
    readonly paramNames: string[];
    arg(indexOrName: number | string): any;
    setArg(indexOrName: number | string, value: any): void;
    skip(result?: any): void;
     readonly result: any;
    setResult(value: any): void;
     readonly originalSkipped: boolean;
    getField(name: string): any;
    setField(name: string, value: any): void;
}
interface PulsePatchOptions {
    params?: string[];
    priority?: number;
}
interface PulsePatchHandle {
    readonly id: string; readonly target: string; readonly kind: "before" | "after" | "replace";
    isEnabled(): boolean;
    enable(): void;
    disable(): void;
    remove(): void;
    stats(): { calls: number; errors: number; slowCalls: number; skippedOffThread: number; skippedNested: number; totalMs: number; avgMs: number; maxMs: number; enabled: boolean; disabledReason: string | null };
}
interface PulsePatchApi {
    readonly allowed: boolean;
    before(type: string, method: string, handler: (call: PulsePatchCall) => void, options?: PulsePatchOptions): PulsePatchHandle;
    after(type: string, method: string, handler: (call: PulsePatchCall) => void, options?: PulsePatchOptions): PulsePatchHandle;
    replace(type: string, method: string, handler: (call: PulsePatchCall) => any, options?: PulsePatchOptions): PulsePatchHandle;
    exists(type: string, method?: string, params?: string[]): boolean;
    methods(type: string): string[];
    list(): any[];
    getField(objOrType: any, name: string): any;
    setField(objOrType: any, name: string, value: any): void;
}

interface PulseHttpOptions {
    json?: boolean;
    headers?: Record<string, string>;
    timeoutMs?: number;
    maxBytes?: number;
}
interface PulseHttpResponse<T = any> {
     ok: boolean;
    status: number;
     url: string;
     headers: Record<string, string>;
    text: string;
    json: T;
    jsonError?: string;
}
interface PulseHttpApi {
    readonly allowed: boolean;
    get<T = any>(url: string, options?: PulseHttpOptions): Promise<PulseHttpResponse<T>>;
    post<T = any>(url: string, body: any, options?: PulseHttpOptions): Promise<PulseHttpResponse<T>>;
    request<T = any>(options: PulseHttpOptions & { url: string; method?: string; body?: any }): Promise<PulseHttpResponse<T>>;
}
interface PulseSongsApi {
    readonly allowed: boolean;
    install(zipUrl: string, options: { folder: string; timeoutMs?: number }): Promise<{ folder: string; path: string; alreadyInstalled: boolean; renamed: boolean; bytes: number }>;
    isInstalled(folder: string): boolean;
    uninstall(folder: string): boolean;
    select(levelId: string, options?: { difficulty?: "Easy" | "Normal" | "Hard" | "Expert" | "ExpertPlus" | string; characteristic?: string; returnHere?: boolean }): boolean;
    readonly directory: string;
}

interface PulseSongCoreLevel { levelId: string; name: string; subName: string; author: string; mappers: string[]; bpm: number; duration: number }

interface PulseModsApi {
    isLoaded(id: string): boolean;
    getVersion(id: string): string | null;
    list(): { id: string; name: string; version: string; kind: "plugin" | "script" }[];
    hasApi(name: string): boolean;
    apis(): string[];
    integrations(): any[];
    SongCore?: {
        areSongsLoaded(): boolean; isLoading(): boolean; getLoadingProgress(): number; getCustomLevelCount(): number;
        isCustomLevel(levelId: string): boolean; getLevel(levelId: string): PulseSongCoreLevel | null; getLevelByHash(hash: string): PulseSongCoreLevel | null;
        refresh(full?: boolean): boolean; [member: string]: any;
    };
    [api: string]: any;
}

interface PulseState<T> {
    (): T;
    (value: T): T;
     peek(): T;
    set(value: T): T;
    update(fn: (value: T) => T): T;
}
type PulseBind<T> = T | (() => T);
type PulseChild = PulseElement | string | number | null | undefined | false | true | (() => any) | PulseChild[];
type PulseLength = number | `${number}%` | "auto";
type PulseEdges = number | [number, number] | [number, number, number, number];
type PulseEasing = "linear" | "inQuad" | "outQuad" | "inOutQuad" | "inCubic" | "outCubic" | "inOutCubic" | "inQuart" | "outQuart" | "inOutQuart"
    | "inExpo" | "outExpo" | "inOutExpo" | "inBack" | "outBack" | "inOutBack" | "outElastic" | "outBounce" | "spring";
interface PulseTiming { duration?: number; delay?: number; easing?: PulseEasing;  repeat?: number | boolean; yoyo?: boolean }
interface PulseAnimatable { opacity?: number; scale?: number; translateX?: number; translateY?: number; rotate?: number; color?: PulseColor; bgColor?: PulseColor; width?: PulseLength; height?: PulseLength }
interface PulsePointer {  x: number;  y: number; down?: boolean; phase?: "start" | "move" | "end" }
interface PulseScrollState { offset: number; max: number; remaining: number; viewport: number; content: number }
type PulseBackground = "panel" | "panel-top" | "title" | "round" | "tint" | "thin" | "stroke" | "stroke-big" | "border" | "fill" | "white" | "fog" | "screen" | (string & {});

interface PulseElement {
    readonly id: number;
    readonly kind: string;
    readonly alive: boolean;
    animate(to: PulseAnimatable, timing?: PulseTiming): Promise<void>;
    set(key: string, value: any): this;
}
interface PulseRef<T = PulseElement> { current: T | null }

interface PulseProps {
    style?: Partial<PulseProps> | (Partial<PulseProps> | null | undefined | false)[];
    key?: string | number;
    ref?: PulseRef | ((element: PulseElement) => void);
    children?: PulseChild;
    width?: PulseBind<PulseLength>; height?: PulseBind<PulseLength>;
    minWidth?: PulseBind<PulseLength>; maxWidth?: PulseBind<PulseLength>; minHeight?: PulseBind<PulseLength>; maxHeight?: PulseBind<PulseLength>;
    grow?: PulseBind<number>; shrink?: PulseBind<number>; flex?: PulseBind<number>;
    direction?: PulseBind<"row" | "column">; gap?: PulseBind<number>;
    padding?: PulseBind<PulseEdges>; paddingX?: PulseBind<number>; paddingY?: PulseBind<number>;
    paddingTop?: PulseBind<number>; paddingRight?: PulseBind<number>; paddingBottom?: PulseBind<number>; paddingLeft?: PulseBind<number>;
    margin?: PulseBind<PulseEdges>; marginX?: PulseBind<number>; marginY?: PulseBind<number>;
    marginTop?: PulseBind<number>; marginRight?: PulseBind<number>; marginBottom?: PulseBind<number>; marginLeft?: PulseBind<number>;
    align?: PulseBind<"start" | "center" | "end" | "stretch">;
    alignSelf?: PulseBind<"start" | "center" | "end" | "stretch">;
    justify?: PulseBind<"start" | "center" | "end" | "between" | "around" | "evenly">;
    position?: PulseBind<"relative" | "absolute">;
    left?: PulseBind<PulseLength>; top?: PulseBind<PulseLength>; right?: PulseBind<PulseLength>; bottom?: PulseBind<PulseLength>;
    hidden?: PulseBind<boolean>; visible?: PulseBind<boolean>;
    opacity?: PulseBind<number>; scale?: PulseBind<number>; translateX?: PulseBind<number>; translateY?: PulseBind<number>; rotate?: PulseBind<number>;
    color?: PulseBind<PulseColor>;
    bg?: PulseBind<PulseBackground | null>; bgColor?: PulseBind<PulseColor>;
    gradient?: PulseBind<[PulseColor, PulseColor] | null>;
    skew?: PulseBind<number>; clip?: PulseBind<boolean>; interactable?: PulseBind<boolean>;
    hover?: PulseAnimatable;
    dragWindow?: boolean;
    transition?: number | PulseTiming | { [P in keyof PulseAnimatable]?: number | PulseTiming };
    layoutTransition?: number | PulseTiming;
    enter?: PulseAnimatable & PulseTiming;
    exit?: PulseAnimatable & PulseTiming;
    onClick?: (pointer: PulsePointer, element: PulseElement) => void;
    onPress?: (pointer: PulsePointer, element: PulseElement) => void;
    onHover?: (hovered: boolean, element: PulseElement) => void;
    onDrag?: (pointer: PulsePointer, element: PulseElement) => void;
}
interface PulseTextProps extends PulseProps {
    text?: PulseBind<string | number>;
    fontSize?: PulseBind<number>; bold?: PulseBind<boolean>; italic?: PulseBind<boolean>;
    textAlign?: PulseBind<"left" | "center" | "right">;
    wrap?: PulseBind<boolean>; overflow?: PulseBind<"visible" | "ellipsis" | "clip">;
    lineSpacing?: PulseBind<number>; richText?: PulseBind<boolean>;
}
interface PulseImageProps extends PulseProps {
    src?: PulseBind<string | null>;
    preserveAspect?: PulseBind<boolean>;
}
interface PulseButtonProps extends PulseTextProps { }
interface PulseScrollProps extends PulseProps {
    onScroll?: (state: PulseScrollState) => void;
    onEndReached?: (state: PulseScrollState) => void;
    threshold?: number;
    arrows?: boolean;
    scrollTo?: number | { offset: number; animated?: boolean };
    scrollSpeed?: number;
}

type PulseModel<T> = PulseState<T> | T;
type PulseOptions<T> = (T | { value: T; label: string })[];
interface PulseBoxProps { width?: PulseLength; height?: PulseLength; minWidth?: PulseLength; maxWidth?: PulseLength; grow?: number; shrink?: number; margin?: PulseEdges; marginTop?: number; marginBottom?: number; marginLeft?: number; marginRight?: number; alignSelf?: "start" | "center" | "end" | "stretch"; key?: string | number; style?: PulseProps["style"] }
interface PulseInputProps<T> extends PulseBoxProps { value?: PulseModel<T>; onChange?: (value: T) => void; disabled?: PulseBind<boolean> }

type PulseScene = "menu" | "game" | "pause";
type PulseAnchor = "world" | "head" | "leftHand" | "rightHand" | "pause" | "track";
interface PulseFloatingHandle { close(): void; isOpen(): boolean; isVisible(): boolean; resetPosition(): void }
interface PulseGameplayTabHandle { remove(): void; isRemoved(): boolean }
interface PulseScreenHandle { open(): boolean; close(): boolean; isOpen(): boolean; remove(): void }

interface PulseSectionBuilder {
    setTitle(title: string): this;
    setColor(color: PulseColor): this;
    addRow(label: string, control: PulseElement | (() => PulseElement), hint?: string): this;
    addText(text: PulseBind<string>, props?: PulseTextProps): this;
    addField(name: string, value: PulseBind<string | number>, inline?: boolean): this;
    addToggle(label: string, props: Parameters<PulseKit["toggle"]>[0] & { hint?: string }): this;
    addCheckbox(label: string, props: Parameters<PulseKit["checkbox"]>[0]): this;
    addSelect<T>(label: string, props: Parameters<PulseKit["select"]>[0] & { hint?: string }): this;
    addRange(label: string, props: Parameters<PulseKit["range"]>[0] & { hint?: string }): this;
    addNumber(label: string, props: Parameters<PulseKit["numberInput"]>[0] & { hint?: string }): this;
    addInput(label: string, props: Parameters<PulseKit["textInput"]>[0] & { hint?: string }): this;
    addRadio(label: string, props: Parameters<PulseKit["radio"]>[0] & { hint?: string }): this;
    addButtons(...buttons: { text: PulseBind<string>; onClick?: () => void; primary?: boolean; disabled?: PulseBind<boolean> }[]): this;
    addElement(element: PulseElement): this;
    build(): PulseElement;
}
interface PulsePanelBuilder {
    setTitle(title: string): this;
    setDescription(text: string): this;
    setColor(color: PulseColor): this;
    setThumbnail(src: string): this;
    setColumns(n: number): this;
    setFooter(text: string): this;
    addSection(section: PulseSectionBuilder | ((s: PulseSectionBuilder) => PulseSectionBuilder | void)): this;
    addField(name: string, value: PulseBind<string | number>, inline?: boolean): this;
    addFields(...fields: ({ name: string; value: PulseBind<string | number>; inline?: boolean } | { name: string; value: PulseBind<string | number>; inline?: boolean }[])[]): this;
    build(props?: PulseProps): PulseElement;
}

interface PulseKit {
    state<T>(initial: T): PulseState<T>;
    computed<T>(fn: () => T): () => T;
    effect(fn: () => void): () => void;
    batch<T>(fn: () => T): T;
    untrack<T>(fn: () => T): T;
    onCleanup(fn: () => void): void;
    createRoot<T>(fn: (dispose: () => void) => T): T;
    ref<T = PulseElement>(): PulseRef<T>;

    el(kind: string, props?: PulseProps | PulseChild, children?: PulseChild): PulseElement;
    view(props?: PulseProps | PulseChild, children?: PulseChild): PulseElement;
    row(props?: PulseProps | PulseChild, children?: PulseChild): PulseElement;
    column(props?: PulseProps | PulseChild, children?: PulseChild): PulseElement;
    text(props: PulseTextProps | PulseBind<string | number>): PulseElement;
    image(props: PulseImageProps): PulseElement;
    button(props: PulseButtonProps | PulseBind<string>): PulseElement;
    primaryButton(props: PulseButtonProps | PulseBind<string>): PulseElement;
    spacer(props?: PulseProps): PulseElement;
    fragment(children?: PulseChild): PulseElement;
    scroll(props?: PulseScrollProps | PulseChild, children?: PulseChild): PulseElement;
    show<T>(when: () => T, render: (value: T) => PulseChild, fallback?: () => PulseChild): PulseElement;
    each<T>(list: () => T[], render: (item: T, index: PulseState<number>) => PulseChild, options?: { key?: keyof T | ((item: T) => any) }): PulseElement;
    animate(target: PulseElement | PulseRef, to: PulseAnimatable, timing?: PulseTiming): Promise<void>;
    lookup(key: string): any;

    textInput(props: PulseInputProps<string> & { placeholder?: string; label?: string; onInput?: (value: string) => void; maxLength?: number; password?: boolean; submitText?: string }): PulseElement;
    numberInput(props: PulseInputProps<number> & { min?: number; max?: number; step?: number; format?: (value: number) => string; label?: string; valueWidth?: number }): PulseElement;
    range(props: PulseInputProps<number> & { min?: number; max?: number; step?: number; format?: (value: number) => string; onInput?: (value: number) => void }): PulseElement;
    toggle(props: PulseInputProps<boolean>): PulseElement;
    checkbox(props: PulseInputProps<boolean> & { label?: string }): PulseElement;
    radio<T>(props: PulseInputProps<T> & { options: PulseOptions<T>; direction?: "row" | "column" }): PulseElement;
    segmented<T>(props: PulseInputProps<T> & { options: PulseOptions<T> }): PulseElement;
    select<T>(props: PulseInputProps<T> & { options: PulseBind<PulseOptions<T>>; placeholder?: string; maxVisible?: number; listWidth?: number; align?: "left" | "center" | "right" }): PulseElement;
    stepper<T>(props: PulseInputProps<T> & { options: PulseBind<PulseOptions<T>>; format?: (value: T) => string }): PulseElement;
    key(props: PulseBoxProps & { text: PulseBind<string>; onClick?: () => void; active?: PulseBind<boolean>; disabled?: PulseBind<boolean>; fontSize?: number; padding?: PulseEdges; paddingX?: number }): PulseElement;
    openKeyboard(options: { value?: string; mode?: "text" | "number"; title?: string; maxLength?: number; password?: boolean; submitText?: string; onInput?: (value: string) => void; onDone?: (value: string | null) => void }): void;
    formRow(props: string | (PulseBoxProps & { label: string; hint?: string }), control: PulseElement): PulseElement;
    section(props: string | (PulseBoxProps & { title?: string; color?: PulseColor }), children?: PulseChild): PulseElement;
    PanelBuilder: { new(): PulsePanelBuilder };
    SectionBuilder: { new(): PulseSectionBuilder };

    theme: { accent: string; accentSoft: string; accentText: string; text: string; muted: string; faint: string; field: string; fieldHover: string; fieldActive: string; border: string; danger: string; fontSize: number; small: number; rowHeight: number };
    readonly Space: { readonly None: 0; readonly Xxs: 0.4; readonly Xs: 0.8; readonly Sm: 1.2; readonly Md: 1.6; readonly Lg: 2.4; readonly Xl: 3.2; readonly Xxl: 4.8; readonly Xxxl: 6.4 };
    readonly Size: { readonly Xxxs: 12; readonly Xxs: 16; readonly Xs: 20; readonly Sm: 28; readonly Md: 40; readonly Lg: 56; readonly Xl: 72; readonly Xxl: 90; readonly Xxxl: 108; readonly Max: 120;
        readonly Full: "100%"; readonly Half: "50%"; readonly Third: "33.333%"; readonly TwoThirds: "66.667%"; readonly Quarter: "25%"; readonly Auto: "auto" };
    readonly FontSize: { readonly Xxs: 2; readonly Xs: 2.3; readonly Sm: 2.6; readonly Md: 3.2; readonly Lg: 3.6; readonly Xl: 4.2; readonly Xxl: 5; readonly Xxxl: 6 };
    readonly Height: { readonly Xs: 3.6; readonly Sm: 5.2; readonly Md: 6.2; readonly Lg: 7; readonly Xl: 8.4 };
    readonly Color: { readonly Accent: string; readonly AccentSoft: string; readonly AccentText: string; readonly Text: string; readonly Muted: string; readonly Faint: string;
        readonly Field: string; readonly FieldHover: string; readonly FieldActive: string; readonly Border: string; readonly Danger: string; readonly Transparent: string; readonly White: string; readonly Black: string };
    readonly Style: { readonly [K in "Panel" | "Card" | "Outlined" | "ListItem" | "Row" | "Column" | "Center" | "Fill" | "Title" | "Heading" | "Body" | "Small" | "Caption" | "Muted" | "Faint" | "Accent" | "Truncate" | "Centered"]: Readonly<PulseTextProps> };
    readonly easings: PulseEasing[];

    screen(options: { text: string; hint?: string; title?: string; main: () => PulseChild; left?: () => PulseChild; right?: () => PulseChild; onOpen?: () => void; onClose?: () => void }): PulseScreenHandle;
    screen(options: { text: string; hint?: string; onClick: () => void }): PulseScreenHandle;
    floating(options: { key: string; width?: number; height?: number; anchor?: PulseAnchor; scenes?: PulseScene[]; position?: [number, number, number]; rotation?: [number, number, number]; render: () => PulseChild; onClose?: () => void; shared?: boolean; draggable?: boolean }): PulseFloatingHandle;
    gameplayTab(options: { name: string; menus?: ("solo" | "online" | "campaign" | "custom")[]; render: () => PulseChild }): PulseGameplayTabHandle;
    scene(): PulseScene | "none";
    isMenuActive(): boolean;
}

interface PulseApi {
    readonly mod: {
        readonly id: string; readonly name: string; readonly version: string;
        readonly author: string | null; readonly description: string | null; readonly kind: "mod" | "script";
        onUnload(fn: () => void): void;
    };
    readonly config: {
        get<T = any>(key: string, fallback?: T): T;
        set(key: string, value: PulseJson | object): void;
        has(key: string): boolean;
        remove(key: string): boolean;
        keys(): string[];
    };
    readonly events: {
        on<K extends keyof PulseEventMap>(name: K, handler: (event: PulseEventMap[K]) => void): () => void;
        on(name: string, handler: (event: any) => void): () => void;
        once<K extends keyof PulseEventMap>(name: K, handler: (event: PulseEventMap[K]) => void): () => void;
        once(name: string, handler: (event: any) => void): () => void;
        off(name: string, handler: (event: any) => void): void;
        emit(name: string, payload?: any): void;
    };
    readonly game: PulseGameApi;
    readonly song: PulseSongApi;
    readonly player: PulsePlayerApi;
    readonly sabers: PulseSabersApi;
    readonly notes: PulseNotesApi;
    readonly obstacles: PulseObstaclesApi;
    readonly gameplay: PulseGameplayApi;
    readonly effects: PulseEffectsApi;
    readonly mods: PulseModsApi;
    readonly kit: PulseKit;
    readonly patch: PulsePatchApi;
    readonly http: PulseHttpApi;
    readonly songs: PulseSongsApi;
}

declare const pulse: PulseApi;
