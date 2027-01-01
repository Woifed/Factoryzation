export type Screen =
  | 'MainMenu'
  | 'WorldSelect'
  | 'CreateWorld'
  | 'MultiplayerConnect'
  | 'Mods'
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

export interface SettingsView {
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

export interface HudView {
  chat: ChatView;
  hotbar: HotbarView;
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
  world_select?: WorldSelectView;
  create_world?: CreateWorldView;
  multiplayer?: MultiplayerView;
  mods?: ModsView;
  settings?: SettingsView;
  inventory?: InventoryView;
}
