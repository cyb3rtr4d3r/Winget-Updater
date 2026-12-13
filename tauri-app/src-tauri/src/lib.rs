mod audit;
mod parser;
mod settings;
mod winget;

use audit::AuditLogEntry;
use parser::WingetPackage;
use settings::AppSettings;
use tauri::{AppHandle, LogicalPosition, LogicalSize, Manager, State, WindowEvent};
use winget::{PackageUpgradeResult, ProcessState, UpgradeOptions};

#[tauri::command]
async fn get_available_upgrades(
    app: AppHandle,
    include_unknown: bool,
) -> Result<Vec<WingetPackage>, String> {
    winget::get_available_upgrades(&app, include_unknown).await
}

#[tauri::command]
async fn upgrade_package(
    app: AppHandle,
    state: State<'_, ProcessState>,
    pkg: WingetPackage,
    options: UpgradeOptions,
) -> Result<PackageUpgradeResult, String> {
    winget::upgrade_package(&app, &state, pkg, options).await
}

#[tauri::command]
async fn cancel_operation(state: State<'_, ProcessState>) -> Result<(), String> {
    winget::cancel_active_process(&state).await
}

#[tauri::command]
async fn pin_package(
    app: AppHandle,
    id: String,
    source: Option<String>,
    package_name: Option<String>,
) -> Result<(), String> {
    winget::pin_package(&app, id, source, package_name).await
}

#[tauri::command]
async fn unpin_package(
    app: AppHandle,
    id: String,
    source: Option<String>,
    package_name: Option<String>,
) -> Result<(), String> {
    winget::unpin_package(&app, id, source, package_name).await
}

#[tauri::command]
fn get_audit_log() -> Vec<AuditLogEntry> {
    audit::read_entries()
}

#[tauri::command]
fn open_audit_log_file() -> Result<String, String> {
    audit::open_log_file()
}

#[tauri::command]
fn record_audit_entry(mut entry: AuditLogEntry) -> Result<(), String> {
    if entry.timestamp.trim().is_empty() {
        entry.timestamp = audit::now_utc_iso();
    }
    if entry.variant.trim().is_empty() {
        entry.variant = audit::VARIANT_TAURI.to_string();
    }
    audit::append_entry(&entry).map(|_| ())
}

#[tauri::command]
fn load_settings() -> AppSettings {
    settings::load_settings()
}

#[tauri::command]
fn save_settings(mut new_settings: AppSettings, app: AppHandle) -> Result<(), String> {
    // Preserve current window geometry if caller did not populate it
    if let Some(window) = app.get_webview_window("main") {
        let scale = window.scale_factor().unwrap_or(1.0);
        let is_max = window.is_maximized().unwrap_or(false);
        new_settings.is_window_maximized = is_max;
        if !is_max {
            if let Ok(size) = window.inner_size() {
                new_settings.window_width = Some(size.width as f64 / scale);
                new_settings.window_height = Some(size.height as f64 / scale);
            }
            if let Ok(pos) = window.outer_position() {
                new_settings.window_left = Some(pos.x as f64 / scale);
                new_settings.window_top = Some(pos.y as f64 / scale);
            }
        }
    }
    settings::save_settings(&new_settings).map(|_| ())
}

#[tauri::command]
fn get_app_version() -> String {
    env!("CARGO_PKG_VERSION").to_string()
}

#[cfg_attr(mobile, tauri::mobile_entry_point)]
pub fn run() {
    tauri::Builder::default()
        .manage(ProcessState::default())
        .setup(|app| {
            if let Some(window) = app.get_webview_window("main") {
                let saved = settings::load_settings();
                if let (Some(w), Some(h)) = (saved.window_width, saved.window_height) {
                    if (820.0..=4000.0).contains(&w) && (560.0..=3000.0).contains(&h) {
                        let _ = window.set_size(LogicalSize::new(w, h));
                    }
                }
                if let (Some(x), Some(y)) = (saved.window_left, saved.window_top) {
                    if (-200.0..=4000.0).contains(&x) && (-100.0..=2500.0).contains(&y) {
                        let _ = window.set_position(LogicalPosition::new(x, y));
                    }
                }
                if saved.is_window_maximized {
                    let _ = window.maximize();
                }

                let win_clone = window.clone();
                window.on_window_event(move |event| {
                    if let WindowEvent::CloseRequested { .. } = event {
                        let mut current = settings::load_settings();
                        let scale = win_clone.scale_factor().unwrap_or(1.0);
                        let is_max = win_clone.is_maximized().unwrap_or(false);
                        current.is_window_maximized = is_max;
                        if !is_max {
                            if let Ok(size) = win_clone.inner_size() {
                                current.window_width = Some(size.width as f64 / scale);
                                current.window_height = Some(size.height as f64 / scale);
                            }
                            if let Ok(pos) = win_clone.outer_position() {
                                current.window_left = Some(pos.x as f64 / scale);
                                current.window_top = Some(pos.y as f64 / scale);
                            }
                        }
                        let _ = settings::save_settings(&current);
                    }
                });
            }
            Ok(())
        })
        .invoke_handler(tauri::generate_handler![
            get_available_upgrades,
            upgrade_package,
            cancel_operation,
            pin_package,
            unpin_package,
            get_audit_log,
            open_audit_log_file,
            record_audit_entry,
            load_settings,
            save_settings,
            get_app_version
        ])
        .run(tauri::generate_context!())
        .expect("Chyba při spouštění Tauri aplikace Winget-Updater");
}
