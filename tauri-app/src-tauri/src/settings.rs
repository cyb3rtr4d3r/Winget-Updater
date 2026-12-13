use serde::{Deserialize, Serialize};
use std::fs;
use std::path::{Path, PathBuf};

pub const SETTINGS_FILE_NAME: &str = "settings-tauri.json";

#[derive(Debug, Clone, Serialize, Deserialize, PartialEq)]
#[serde(rename_all = "camelCase", default)]
pub struct AppSettings {
    pub use_silent: bool,
    pub accept_package_agreements: bool,
    pub include_unknown: bool,
    pub theme_preference: String,
    pub window_width: Option<f64>,
    pub window_height: Option<f64>,
    pub window_left: Option<f64>,
    pub window_top: Option<f64>,
    pub is_window_maximized: bool,
    pub sort_column: String,
    pub sort_descending: bool,
    pub show_pinned: bool,
}

impl Default for AppSettings {
    fn default() -> Self {
        Self {
            use_silent: true,
            accept_package_agreements: true,
            include_unknown: false,
            theme_preference: "System".to_string(),
            window_width: None,
            window_height: None,
            window_left: None,
            window_top: None,
            is_window_maximized: false,
            sort_column: "Name".to_string(),
            sort_descending: false,
            show_pinned: true,
        }
    }
}

pub fn primary_settings_path() -> Option<PathBuf> {
    std::env::current_exe()
        .ok()
        .and_then(|p| p.parent().map(|dir| dir.join(SETTINGS_FILE_NAME)))
}

pub fn fallback_settings_path() -> PathBuf {
    let base = std::env::var_os("LOCALAPPDATA")
        .map(PathBuf::from)
        .unwrap_or_else(std::env::temp_dir);
    base.join("Winget-Updater").join(SETTINGS_FILE_NAME)
}

pub fn load_settings_with_paths(primary: Option<&Path>, fallback: &Path) -> AppSettings {
    if let Some(p) = primary {
        if let Some(settings) = try_load_from(p) {
            return settings;
        }
    }

    if let Some(settings) = try_load_from(fallback) {
        return settings;
    }

    AppSettings::default()
}

pub fn save_settings_with_paths(
    settings: &AppSettings,
    primary: Option<&Path>,
    fallback: &Path,
) -> Result<PathBuf, String> {
    if let Some(p) = primary {
        if try_save_to(p, settings).is_ok() {
            return Ok(p.to_path_buf());
        }
    }

    try_save_to(fallback, settings).map(|_| fallback.to_path_buf())
}

pub fn load_settings() -> AppSettings {
    let primary = primary_settings_path();
    let fallback = fallback_settings_path();
    load_settings_with_paths(primary.as_deref(), &fallback)
}

pub fn save_settings(settings: &AppSettings) -> Result<PathBuf, String> {
    let primary = primary_settings_path();
    let fallback = fallback_settings_path();
    save_settings_with_paths(settings, primary.as_deref(), &fallback)
}

fn try_load_from(path: &Path) -> Option<AppSettings> {
    let raw = fs::read_to_string(path).ok()?;
    serde_json::from_str::<AppSettings>(&raw).ok()
}

fn try_save_to(path: &Path, settings: &AppSettings) -> Result<(), String> {
    if let Some(parent) = path.parent() {
        fs::create_dir_all(parent).map_err(|e| format!("Failed to create directory: {e}"))?;
    }
    let json = serde_json::to_string_pretty(settings)
        .map_err(|e| format!("Failed to serialize settings: {e}"))?;
    fs::write(path, json).map_err(|e| format!("Failed to write settings: {e}"))
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::time::{SystemTime, UNIX_EPOCH};

    fn unique_temp_dir() -> PathBuf {
        let nanos = SystemTime::now()
            .duration_since(UNIX_EPOCH)
            .unwrap()
            .as_nanos();
        let dir = std::env::temp_dir().join(format!("winget_updater_tauri_test_{nanos}"));
        fs::create_dir_all(&dir).unwrap();
        dir
    }

    #[test]
    fn load_missing_file_returns_defaults() {
        let dir = unique_temp_dir();
        let loaded = load_settings_with_paths(
            Some(&dir.join("missing.json")),
            &dir.join("fallback.json"),
        );
        assert!(loaded.use_silent);
        assert!(loaded.accept_package_agreements);
        assert!(!loaded.include_unknown);
        assert_eq!(loaded.theme_preference, "System");
        assert_eq!(loaded.sort_column, "Name");
        assert!(!loaded.sort_descending);
        let _ = fs::remove_dir_all(&dir);
    }

    #[test]
    fn save_and_load_round_trip_and_camel_case_keys() {
        let dir = unique_temp_dir();
        let primary = dir.join(SETTINGS_FILE_NAME);
        let fallback = dir.join("fallback.json");

        let expected = AppSettings {
            use_silent: false,
            accept_package_agreements: false,
            include_unknown: true,
            theme_preference: "Light".to_string(),
            window_width: Some(1280.0),
            window_height: Some(820.0),
            window_left: Some(120.0),
            window_top: Some(60.0),
            is_window_maximized: true,
            sort_column: "Status".to_string(),
            sort_descending: true,
            show_pinned: false,
        };

        let saved_path = save_settings_with_paths(&expected, Some(&primary), &fallback).unwrap();
        assert_eq!(saved_path, primary);

        let raw = fs::read_to_string(&primary).unwrap();
        assert!(raw.contains("\"useSilent\": false"));
        assert!(raw.contains("\"themePreference\": \"Light\""));
        assert!(raw.contains("\"sortColumn\": \"Status\""));
        assert!(raw.contains("\"showPinned\": false"));

        let actual = load_settings_with_paths(Some(&primary), &fallback);
        assert_eq!(actual, expected);
        let _ = fs::remove_dir_all(&dir);
    }

    #[test]
    fn corrupted_json_returns_defaults() {
        let dir = unique_temp_dir();
        let primary = dir.join(SETTINGS_FILE_NAME);
        fs::write(&primary, "{ broken json !!!").unwrap();

        let loaded = load_settings_with_paths(Some(&primary), &dir.join("fallback.json"));
        assert_eq!(loaded, AppSettings::default());
        let _ = fs::remove_dir_all(&dir);
    }
}
