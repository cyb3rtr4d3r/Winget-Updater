mod parser;
mod winget;

use parser::WingetPackage;
use tauri::{AppHandle, State};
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

#[cfg_attr(mobile, tauri::mobile_entry_point)]
pub fn run() {
    tauri::Builder::default()
        .manage(ProcessState::default())
        .invoke_handler(tauri::generate_handler![
            get_available_upgrades,
            upgrade_package,
            cancel_operation
        ])
        .run(tauri::generate_context!())
        .expect("Chyba při spouštění Tauri aplikace Winget-Updater");
}
