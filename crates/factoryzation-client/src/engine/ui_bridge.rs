#![allow(dead_code)]
// Прозрачный WebView-оверлей (wry/WebView2) поверх окна winit.
// React-приложение рендерит все меню и инвентарь, а Rust остаётся
// источником истины: состояние приходит через __FZ_SET_STATE__, действия
// возвращаются JSON-строками через window.ipc.postMessage.

use std::borrow::Cow;
use std::collections::VecDeque;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex};

use winit::window::Window;
use wry::{
    Rect, WebView, WebViewBuilder,
    dpi::{PhysicalPosition, PhysicalSize},
    http::{Response, StatusCode, header::CONTENT_TYPE},
};

const INDEX_HTML: &str = include_str!("../../../../ui/dist/index.html");
const APP_JS: &str = include_str!("../../../../ui/dist/assets/app.js");
const APP_CSS: &str = include_str!("../../../../ui/dist/assets/app.css");

/// В игровом режиме WebView занимает только нижнюю полосу окна, чтобы не
/// перехватывать клики в центре (курсор захвачен и заперт там). Полоса
/// достаточно высока для чата/хотбара, но ниже центра экрана.
const HUD_STRIP_RATIO: f32 = 0.48;

pub(crate) type AtlasPngShared = Arc<Mutex<Option<Vec<u8>>>>;

#[derive(Clone, Copy, PartialEq, Eq)]
struct LayoutState {
    width: u32,
    height: u32,
    interactive: bool,
}

pub struct UiBridge {
    webview: WebView,
    ipc: Arc<Mutex<VecDeque<String>>>,
    atlas_png: AtlasPngShared,
    visible: AtomicBool,
    layout: Mutex<LayoutState>,
    /// HWND дочернего окна WebView (Windows): в HUD-режиме оно отключается
    /// (`EnableWindow(FALSE)`), чтобы wry не перехватывал фокус у winit.
    child_hwnd: isize,
}

impl UiBridge {
    pub fn new(
        window: &Arc<Window>,
        atlas_png: AtlasPngShared,
        mod_roots: std::collections::HashMap<String, std::path::PathBuf>,
        width: u32,
        height: u32,
        visible: bool,
    ) -> Result<Self, String> {
        let ipc: Arc<Mutex<VecDeque<String>>> = Arc::new(Mutex::new(VecDeque::new()));
        let ipc_handler = {
            let ipc = ipc.clone();
            move |request: wry::http::Request<String>| {
                if let Ok(mut q) = ipc.lock() {
                    q.push_back(request.into_body());
                }
            }
        };

        let protocol_atlas = atlas_png.clone();
        // Корни модов канонизируются один раз: дальше — защита от path
        // traversal (`../`) при чтении файлов мода.
        let mod_roots: std::collections::HashMap<String, std::path::PathBuf> = mod_roots
            .into_iter()
            .filter_map(|(id, root)| root.canonicalize().ok().map(|r| (id, r)))
            .collect();
        let custom_protocol = move |_id: wry::WebViewId<'_>,
                                    request: wry::http::Request<Vec<u8>>|
              -> Response<Cow<'static, [u8]>> {
            let path = request.uri().path();
            // Файлы мода: `<корень мода>/<путь>` (JS-скрипты, картинки панелей).
            if let Some(rest) = path.strip_prefix("/mod/") {
                return match read_mod_file(&mod_roots, rest) {
                    Some((bytes, mime)) => Response::builder()
                        .status(StatusCode::OK)
                        .header(CONTENT_TYPE, mime)
                        .body(Cow::Owned(bytes))
                        .unwrap_or_else(|_| not_found()),
                    None => not_found(),
                };
            }
            let response = match path {
                "/" | "/index.html" => Some((INDEX_HTML, "text/html; charset=utf-8")),
                "/assets/app.js" => Some((APP_JS, "text/javascript; charset=utf-8")),
                "/assets/app.css" => Some((APP_CSS, "text/css; charset=utf-8")),
                "/atlas.png" => None,
                _ => None,
            };
            if path == "/atlas.png" {
                let bytes = protocol_atlas.lock().ok().and_then(|g| g.clone());
                if let Some(bytes) = bytes {
                    return Response::builder()
                        .status(StatusCode::OK)
                        .header(CONTENT_TYPE, "image/png")
                        .body(Cow::Owned(bytes))
                        .unwrap_or_else(|_| not_found());
                }
                return not_found();
            }
            match response {
                Some((body, mime)) => Response::builder()
                    .status(StatusCode::OK)
                    .header(CONTENT_TYPE, mime)
                    .body(Cow::Borrowed(body.as_bytes()))
                    .unwrap_or_else(|_| not_found()),
                None => not_found(),
            }
        };

        #[cfg(target_os = "windows")]
        let url = "http://fz.localhost/index.html";
        #[cfg(not(target_os = "windows"))]
        let url = "fz://localhost/index.html";

        let mut builder = WebViewBuilder::new()
            .with_transparent(true)
            .with_bounds(Rect {
                position: PhysicalPosition::new(0, 0).into(),
                size: PhysicalSize::new(width.max(1) as i32, height.max(1) as i32).into(),
            })
            .with_initialization_script("window.__FZ_SET_STATE__ = window.__FZ_SET_STATE__ || function(){};")
            .with_custom_protocol("fz".to_string(), custom_protocol)
            .with_ipc_handler(ipc_handler)
            .with_url(url);
        #[cfg(target_os = "windows")]
        {
            // WebView2 по умолчанию перехватывает часть клавиш (в т.ч. Escape)
            // как браузерные акселераторы, и keydown не доходит до React.
            use wry::WebViewBuilderExtWindows;
            builder = builder.with_browser_accelerator_keys(false);
        }

        let webview = builder
            .build_as_child(window)
            .map_err(|e| format!("WebView init failed: {e}"))?;

        let _ = webview.set_visible(visible);
        if visible {
            let _ = webview.focus();
        }

        let child_hwnd = find_webview_child_hwnd(window);

        Ok(Self {
            webview,
            ipc,
            atlas_png,
            visible: AtomicBool::new(visible),
            layout: Mutex::new(LayoutState {
                width: width.max(1),
                height: height.max(1),
                interactive: true,
            }),
            child_hwnd,
        })
    }

    pub fn drain_ipc(&self) -> Vec<String> {
        let mut out = Vec::new();
        if let Ok(mut q) = self.ipc.lock() {
            while let Some(s) = q.pop_front() {
                out.push(s);
            }
        }
        out
    }

    pub fn is_visible(&self) -> bool {
        self.visible.load(Ordering::Relaxed)
    }

    pub fn set_visible(&self, visible: bool, focus: bool) {
        if self.visible.swap(visible, Ordering::Relaxed) != visible {
            let _ = self.webview.set_visible(visible);
        }
        if visible && focus {
            let _ = self.webview.focus();
        } else if !visible {
            let _ = self.webview.focus_parent();
        }
    }

    pub fn is_interactive(&self) -> bool {
        self.layout.lock().map(|l| l.interactive).unwrap_or(true)
    }

    pub fn set_layout(&self, width: u32, height: u32, interactive: bool) {
        let width = width.max(1);
        let height = height.max(1);
        let Ok(mut layout) = self.layout.lock() else {
            return;
        };
        let next = LayoutState {
            width,
            height,
            interactive,
        };
        if *layout == next {
            return;
        }
        *layout = next;
        drop(layout);
        self.apply_layout(next);
    }

    pub fn resize(&self, width: u32, height: u32) {
        let width = width.max(1);
        let height = height.max(1);
        let Ok(mut layout) = self.layout.lock() else {
            return;
        };
        if layout.width == width && layout.height == height {
            return;
        }
        layout.width = width;
        layout.height = height;
        let next = *layout;
        drop(layout);
        self.apply_layout(next);
    }

    fn apply_layout(&self, layout: LayoutState) {
        // В неинтерактивном HUD-режиме дочерний WebView отключается: иначе
        // wry в обработчике WM_SETFOCUS родителя переводит фокус обратно на
        // WebView, и winit перестаёт получать клавиатуру и DeviceEvent::MouseMotion.
        self.set_child_enabled(layout.interactive);
        let (x, y, width, height) = if layout.interactive {
            (0i32, 0i32, layout.width as i32, layout.height as i32)
        } else {
            let strip_h = ((layout.height as f32 * HUD_STRIP_RATIO).round() as i32)
                .clamp(1, layout.height as i32);
            (
                0,
                layout.height as i32 - strip_h,
                layout.width as i32,
                strip_h,
            )
        };
        let _ = self.webview.set_bounds(Rect {
            position: PhysicalPosition::new(x, y).into(),
            size: PhysicalSize::new(width, height).into(),
        });
    }

    pub fn focus_webview(&self) {
        let _ = self.webview.focus();
    }

    pub fn focus_parent(&self) {
        let _ = self.webview.focus_parent();
    }

    fn set_child_enabled(&self, enabled: bool) {
        #[cfg(target_os = "windows")]
        if self.child_hwnd != 0 {
            unsafe {
                windows_sys::Win32::UI::Input::KeyboardAndMouse::EnableWindow(
                    self.child_hwnd,
                    if enabled { 1 } else { 0 },
                );
            }
        }
        #[cfg(not(target_os = "windows"))]
        let _ = enabled;
    }

    /// Передать JSON-снапшот в React. JSON сериализуется ещё раз через
    /// serde_json, чтобы получить корректно экранированный JS-литерал.
    pub fn push_snapshot(&self, snapshot_json: &str) {
        let Ok(js_string) = serde_json::to_string(snapshot_json) else {
            return;
        };
        let script = format!("window.__FZ_SET_STATE__ && window.__FZ_SET_STATE__({js_string});");
        let _ = self.webview.evaluate_script(&script);
    }

    /// Атлас PNG обновляется при (пере)создании рендерера.
    pub fn set_atlas_png(&self, png: Option<Vec<u8>>) {
        if let Ok(mut guard) = self.atlas_png.lock() {
            *guard = png;
        }
    }
}

#[cfg(target_os = "windows")]
fn find_webview_child_hwnd(window: &Window) -> isize {
    use winit::raw_window_handle::{HasWindowHandle, RawWindowHandle};
    use windows_sys::Win32::Foundation::{BOOL, HWND, LPARAM};
    use windows_sys::Win32::UI::WindowsAndMessaging::{EnumChildWindows, GetClassNameW};

    let parent = match window.window_handle().map(|h| h.as_raw()) {
        Ok(RawWindowHandle::Win32(handle)) => handle.hwnd.get() as HWND,
        _ => return 0,
    };

    struct Search {
        hwnd: HWND,
    }

    unsafe extern "system" fn enum_proc(hwnd: HWND, lparam: LPARAM) -> BOOL {
        unsafe {
            let search = &mut *(lparam as *mut Search);
            let mut buf = [0u16; 64];
            let len = GetClassNameW(hwnd, buf.as_mut_ptr(), buf.len() as i32);
            if len > 0 {
                let name = String::from_utf16_lossy(&buf[..len as usize]);
                if name == "WRY_WEBVIEW" {
                    search.hwnd = hwnd;
                    return 0;
                }
            }
        }
        1
    }

    let mut search = Search { hwnd: 0 };
    unsafe {
        EnumChildWindows(parent, Some(enum_proc), &mut search as *mut _ as LPARAM);
    }
    search.hwnd
}

#[cfg(not(target_os = "windows"))]
fn find_webview_child_hwnd(_window: &Window) -> isize {
    0
}

fn not_found() -> Response<Cow<'static, [u8]>> {
    Response::builder()
        .status(StatusCode::NOT_FOUND)
        .header(CONTENT_TYPE, "text/plain")
        .body(Cow::Borrowed(b"Not found".as_slice()))
        .unwrap_or_else(|_| Response::new(Cow::Borrowed(b"".as_slice())))
}

/// Читает файл мода по `rest = "<mod_id>/<путь>"`. `None` — мода нет, путь
/// вне корня или файла нет (защита от path traversal).
fn read_mod_file(
    roots: &std::collections::HashMap<String, std::path::PathBuf>,
    rest: &str,
) -> Option<(Vec<u8>, &'static str)> {
    let (mod_id, file) = rest.split_once('/')?;
    if file.is_empty() {
        return None;
    }
    let root = roots.get(mod_id)?;
    let candidate = root.join(file);
    // Канонизация выявляет `../` и симлинки за пределами корня мода.
    let canonical = candidate.canonicalize().ok()?;
    if !canonical.starts_with(root) {
        return None;
    }
    let bytes = std::fs::read(&canonical).ok()?;
    let mime = mime_for(&canonical);
    Some((bytes, mime))
}

/// Минимальный набор MIME-типов для файлов модов.
fn mime_for(path: &std::path::Path) -> &'static str {
    match path.extension().and_then(|e| e.to_str()).unwrap_or("") {
        "html" => "text/html; charset=utf-8",
        "js" | "mjs" => "text/javascript; charset=utf-8",
        "css" => "text/css; charset=utf-8",
        "json" => "application/json; charset=utf-8",
        "txt" | "md" => "text/plain; charset=utf-8",
        "png" => "image/png",
        "jpg" | "jpeg" => "image/jpeg",
        "gif" => "image/gif",
        "webp" => "image/webp",
        "svg" => "image/svg+xml",
        "wgsl" => "text/plain; charset=utf-8",
        _ => "application/octet-stream",
    }
}
