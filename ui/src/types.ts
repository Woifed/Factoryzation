export type Screen =
  | 'MainMenu'
  | 'WorldSelect'
  | 'CreateWorld'
  | 'MultiplayerConnect'
  | 'Mods'
  | 'Avatars'
  | 'Playing'
  | 'Paused'
  | 'Settings';

export type StorageTarget = 'player' | 'open';

export interface SlotStack {
  block: number;
  item: number;
  count: number;
}

export interface StorageView {
  id: number;
  kind: 'Player' | 'Creative' | 'Chest';
  title: string | null;
  rows: number;
  cols: number;
  size: number;
  read_only: boolean;
  slots: SlotStack[];
}

export interface InventoryView {
  selected_slot: number;
  open_scroll_offset: number;
  creative: boolean;
  held: SlotStack;
  player: StorageView;
  open: StorageView | null;
  dragging: boolean;
  drag_slots: number[];
  drag_storage: StorageTarget | null;
  hover: { storage: StorageTarget; slot: number } | null;
}

export interface WorldSelectView {
  worlds: string[];
  scroll: number;
  max_visible: number;
  confirm_delete: string | null;
  status: string | null;
}

export interface CreateWorldView {
  name: string;
  seed: string;
  mode: 'Survival' | 'Creative';
  sliders: number[];
  preview: string | null;
}

export interface MultiplayerView {
  ip: string;
  port: string;
  status: string;
}

export type ModSide = 'client' | 'server' | 'global';

/** Виджет панели мода (зеркало `ModWidget` из движка, тег `type`). */
export type ModWidget =
  | { type: 'row'; children: ModWidget[] }
  | { type: 'column'; children: ModWidget[] }
  | { type: 'label'; text: string }
  | { type: 'button'; text: string; action: string; disabled?: boolean }
  | { type: 'checkbox'; label: string; checked?: boolean; action: string }
  | {
      type: 'slider';
      label?: string;
      min: number;
      max: number;
      value: number;
      action: string;
    }
  | {
      type: 'textfield';
      placeholder?: string;
      value?: string;
      action: string;
    }
  | { type: 'progress'; value?: number; label?: string }
  | { type: 'image'; src: string; width?: number | null; height?: number | null }
  | { type: 'spacer'; size?: number };

/** Открытая панель мода из `ModGuiRegistry::snapshot`. */
export interface ModPanelView {
  mod: string;
  id: string;
  title: string;
  width?: number | null;
  widgets: ModWidget[];
}

/** UI-скрипт из манифеста мода (`manifest.ui`). */
export interface ModUiScript {
  mod: string;
  url: string;
}

export interface ModEntry {
  id: string;
  name: string;
  version: string;
  author: string;
  description: string;
  side: ModSide;
  state: string;
  dependencies: string[];
}

export interface ModsView {
  mods: ModEntry[];
  errors: string[];
}

export interface AvatarView {
  available: string[];
  selected: string;
}

export interface SettingsView {
  avatar?: string;
  vsync: boolean;
  fov: number;
  simulation_distance: number;
  mouse_sensitivity: number;
  master_volume: number;
  grass_distance: number;
  lod_distance: number;
  world_saturation: number;
}

export interface BlockMeta {
  id: number;
  name: string;
  top_tex: number;
  side_tex: number;
  bottom_tex: number;
  size: number;
  scale_width_only: boolean;
  trunk: boolean;
}

export interface ItemMeta {
  id: number;
  name: string;
  icon: string;
}

export interface UiMeta {
  atlas: { url: string; tile_size: number; columns: number; rows: number };
  blocks: BlockMeta[];
  items: ItemMeta[];
  slider_ranges: [number, number][];
}

export interface ChatMessageView {
  text: string;
  color: [number, number, number];
  time: number;
}

export interface ChatView {
  open: boolean;
  input: string;
  messages: ChatMessageView[];
  suggestions: string[];
  selected_index: number;
  game_time: number;
}

export interface HotbarView {
  selected_slot: number;
  slots: SlotStack[];
  mining_progress: number;
  mining_time: number;
}

/** Отладочный оверлей (кнопка F3 / `show_fps`), рисуется React. */
export interface FpsView {
  fps: number;
  x: number;
  y: number;
  z: number;
  speed: number;
  chunks: number;
  time: number;
}

export interface HudView {
  chat: ChatView;
  hotbar: HotbarView;
  fps?: FpsView | null;
}

export interface Viewport {
  width: number;
  height: number;
}

export interface UiState {
  screen: Screen;
  inventory_open: boolean;
  meta: UiMeta;
  viewport?: Viewport;
  hud?: HudView;
  /** Открытые GUI-панели модов (оверлей поверх Playing). */
  mod_gui?: ModPanelView[];
  /** UI-скрипты модов — подгружаются один раз при первом снапшоте. */
  mod_ui_scripts?: ModUiScript[];
  world_select?: WorldSelectView;
  create_world?: CreateWorldView;
  multiplayer?: MultiplayerView;
  mods?: ModsView;
  avatars?: AvatarView;
  settings?: SettingsView;
  inventory?: InventoryView;
}
