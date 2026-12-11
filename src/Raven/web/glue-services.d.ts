// Generado por WolfGlue a partir de las clases con [GlueService]. No editar: se regenera al compilar.
// Uso: /// <reference path="glue-services.d.ts" />  y despues  await glue.services.<servicio>.<metodo>(...)

interface GlueServices {
  /** Lo que la interfaz puede llamar: glue.services.raven.*. */
  raven: {
    getState(): Promise<GlueTypes.StateDto>;
    /** Envía un mensaje; el texto llega en el evento raven.delta y devuelve el estado final. */
    send(text: string): Promise<GlueTypes.StateDto>;
    stop(): Promise<void>;
    restore(id: number): Promise<GlueTypes.StateDto>;
    undo(): Promise<GlueTypes.StateDto>;
    pin(id: number, pinned: boolean): Promise<GlueTypes.StateDto>;
    reset(): Promise<GlueTypes.StateDto>;
    getSettings(): Promise<GlueTypes.SettingsDto>;
    saveSettings(settings: GlueTypes.SettingsDto): Promise<void>;
    connectors(): Promise<GlueTypes.ConnectorInfoDto[]>;
    listModels(): Promise<string[]>;
    avatarState(): Promise<GlueTypes.AvatarStateDto>;
    avatarSetOpen(open: boolean): Promise<GlueTypes.AvatarStateDto>;
    avatarSetPath(path: string): Promise<GlueTypes.AvatarStateDto>;
    getBehavior(): Promise<GlueTypes.BehaviorDto>;
    saveBehavior(b: GlueTypes.BehaviorDto): Promise<GlueTypes.BehaviorDto>;
    /** Fuerza un pensamiento ahora (prueba); no altera el reloj de los siguientes. */
    thinkNow(): Promise<void>;
  };
}

declare namespace GlueTypes {
  /** Una sección del contexto tal como la ve la interfaz. */
  interface SectionDto {
    id: number;
    role: string;
    text: string;
    topic: string | null;
    state: string;
    pinned: boolean;
    replacedBy: number | null;
    replaces: number[] | null;
  }
  /** Todo lo que la interfaz necesita para pintarse. */
  interface StateDto {
    sections: GlueTypes.SectionDto[];
    activeTokens: number;
    canUndo: boolean;
    busy: boolean;
    phase: string;
    connector: string;
    model: string;
    mode: string;
    notice: string | null;
  }
  /** Ajustes editables. ApiKey solo viaja de la interfaz a C# (al leer va vacía y HasApiKey dice si hay). */
  interface SettingsDto {
    connector: string;
    model: string;
    baseUrl: string;
    apiKey: string;
    hasApiKey: boolean;
    mode: string;
    minTokens: number;
  }
  interface ConnectorInfoDto {
    id: string;
    hasBaseUrl: boolean;
  }
  /** Estado del avatar de escritorio. */
  interface AvatarStateDto {
    open: boolean;
    path: string;
    error: string | null;
    supported: boolean;
    renderer: string;
  }
  /** Una personalidad predefinida. */
  interface PresetDto {
    name: string;
    playful: number;
    serious: number;
    temper: number;
    talkative: number;
    mischief: number;
    kindness: number;
  }
  /** Personalidad, pensamientos y mirada del avatar. Paid avisa de que un conector de pago gastaría tokens al pensar. */
  interface BehaviorDto {
    thoughts: boolean;
    minSeconds: number;
    maxSeconds: number;
    preset: string;
    playful: number;
    serious: number;
    temper: number;
    talkative: number;
    mischief: number;
    kindness: number;
    notes: string;
    activity: string;
    followCursor: boolean;
    paid: boolean;
    recent: string[];
    presets: GlueTypes.PresetDto[];
    script: string;
    startHidden: boolean;
  }
}

declare const glue: {
  readonly services: GlueServices;
  call(name: string, args?: unknown): Promise<any>;
  on(name: string, fn: (data: any) => void): () => void;
  off(name: string, fn: (data: any) => void): void;
  emit(name: string, data?: unknown, options?: { to?: string }): void;
  readonly [key: string]: any;
};
