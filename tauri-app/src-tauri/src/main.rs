#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

fn main() {
    winget_updater_tauri_lib::run();
}
