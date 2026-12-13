use serde::{Deserialize, Serialize};
use std::fs::{self, OpenOptions};
use std::io::Write;
use std::path::{Path, PathBuf};
use std::time::{SystemTime, UNIX_EPOCH};

pub const AUDIT_LOG_FILE_NAME: &str = "audit-log.jsonl";
pub const AUDIT_LOG_ROTATED_FILE_NAME: &str = "audit-log.1.jsonl";
pub const DEFAULT_MAX_BYTES: u64 = 5 * 1024 * 1024; // 5 MB
pub const VARIANT_TAURI: &str = "tauri";

#[cfg(windows)]
const CREATE_NO_WINDOW: u32 = 0x0800_0000;

#[derive(Debug, Clone, Serialize, Deserialize, PartialEq, Eq)]
#[serde(rename_all = "camelCase")]
pub struct AuditLogEntry {
    pub timestamp: String,
    pub variant: String,
    pub action: String,
    pub package_id: String,
    pub package_name: String,
    pub from_version: Option<String>,
    pub to_version: Option<String>,
    pub source: String,
    pub status: String,
    pub exit_code: i32,
    pub duration_ms: u64,
    pub error_message: Option<String>,
}

/// Formats a `SystemTime` as ISO-8601 UTC (`YYYY-MM-DDTHH:MM:SSZ`) without extra crates.
pub fn format_utc_timestamp(time: SystemTime) -> String {
    let secs = time
        .duration_since(UNIX_EPOCH)
        .unwrap_or_default()
        .as_secs();
    let days = (secs / 86_400) as i64;
    let rem = secs % 86_400;
    let hour = rem / 3_600;
    let minute = (rem % 3_600) / 60;
    let second = rem % 60;

    // Howard Hinnant's civil_from_days algorithm (days since 1970-01-01)
    let z = days + 719_468;
    let era = if z >= 0 { z } else { z - 146_096 } / 146_097;
    let doe = (z - era * 146_097) as u64; // [0, 146096]
    let yoe = (doe - doe / 1460 + doe / 36_524 - doe / 146_096) / 365; // [0, 399]
    let y = (yoe as i64) + era * 400;
    let doy = doe - (365 * yoe + yoe / 4 - yoe / 100); // [0, 365]
    let mp = (5 * doy + 2) / 153; // [0, 11]
    let d = doy - (153 * mp + 2) / 5 + 1; // [1, 31]
    let m = if mp < 10 { mp + 3 } else { mp - 9 }; // [1, 12]
    let year = y + if m <= 2 { 1 } else { 0 };

    format!("{year:04}-{m:02}-{d:02}T{hour:02}:{minute:02}:{second:02}Z")
}

pub fn now_utc_iso() -> String {
    format_utc_timestamp(SystemTime::now())
}

pub fn primary_audit_log_path() -> Option<PathBuf> {
    std::env::current_exe()
        .ok()
        .and_then(|p| p.parent().map(|dir| dir.join(AUDIT_LOG_FILE_NAME)))
}

pub fn fallback_audit_log_path() -> PathBuf {
    let base = std::env::var_os("LOCALAPPDATA")
        .map(PathBuf::from)
        .unwrap_or_else(std::env::temp_dir);
    base.join("Winget-Updater").join(AUDIT_LOG_FILE_NAME)
}

fn rotated_path_for(path: &Path) -> PathBuf {
    path.with_file_name(AUDIT_LOG_ROTATED_FILE_NAME)
}

fn rotate_if_needed(path: &Path, max_bytes: u64) -> Result<(), String> {
    if max_bytes == 0 {
        return Ok(());
    }

    let Ok(meta) = fs::metadata(path) else {
        return Ok(());
    };

    if meta.len() >= max_bytes {
        let rotated = rotated_path_for(path);
        if rotated.exists() {
            fs::remove_file(&rotated)
                .map_err(|e| format!("Nepodařilo se odstranit starý rotovaný audit log: {e}"))?;
        }
        fs::rename(path, &rotated)
            .map_err(|e| format!("Nepodařilo se rotovat audit log: {e}"))?;
    }

    Ok(())
}

pub fn append_entry_to_path(
    path: &Path,
    entry: &AuditLogEntry,
    max_bytes: u64,
) -> Result<(), String> {
    if let Some(parent) = path.parent() {
        fs::create_dir_all(parent)
            .map_err(|e| format!("Nepodařilo se vytvořit složku pro audit log: {e}"))?;
    }

    rotate_if_needed(path, max_bytes)?;

    let json = serde_json::to_string(entry)
        .map_err(|e| format!("Nepodařilo se serializovat záznam audit logu: {e}"))?;

    let mut file = OpenOptions::new()
        .create(true)
        .append(true)
        .open(path)
        .map_err(|e| format!("Nepodařilo se otevřít audit log pro zápis: {e}"))?;

    file.write_all(json.as_bytes())
        .and_then(|_| file.write_all(b"\n"))
        .map_err(|e| format!("Nepodařilo se zapsat záznam do audit logu: {e}"))
}

pub fn append_entry_with_paths(
    entry: &AuditLogEntry,
    primary: Option<&Path>,
    fallback: &Path,
    max_bytes: u64,
) -> Result<PathBuf, String> {
    if let Some(p) = primary {
        if append_entry_to_path(p, entry, max_bytes).is_ok() {
            return Ok(p.to_path_buf());
        }
    }

    append_entry_to_path(fallback, entry, max_bytes).map(|_| fallback.to_path_buf())
}

pub fn append_entry(entry: &AuditLogEntry) -> Result<PathBuf, String> {
    let primary = primary_audit_log_path();
    let fallback = fallback_audit_log_path();
    append_entry_with_paths(entry, primary.as_deref(), &fallback, DEFAULT_MAX_BYTES)
}

pub fn read_entries_from_path(path: &Path) -> Vec<AuditLogEntry> {
    let Ok(content) = fs::read_to_string(path) else {
        return Vec::new();
    };

    let mut entries = Vec::new();
    for (idx, raw_line) in content.lines().enumerate() {
        let line = if idx == 0 {
            raw_line.trim_start_matches('\u{feff}').trim()
        } else {
            raw_line.trim()
        };
        if line.is_empty() {
            continue;
        }
        if let Ok(entry) = serde_json::from_str::<AuditLogEntry>(line) {
            entries.push(entry);
        }
    }

    entries.reverse();
    entries
}

pub fn read_entries_with_paths(primary: Option<&Path>, fallback: &Path) -> Vec<AuditLogEntry> {
    if let Some(p) = primary {
        if p.exists() {
            return read_entries_from_path(p);
        }
    }

    if fallback.exists() {
        return read_entries_from_path(fallback);
    }

    Vec::new()
}

pub fn read_entries() -> Vec<AuditLogEntry> {
    let primary = primary_audit_log_path();
    let fallback = fallback_audit_log_path();
    read_entries_with_paths(primary.as_deref(), &fallback)
}

pub fn resolve_open_target(primary: Option<&Path>, fallback: &Path) -> PathBuf {
    if let Some(p) = primary {
        if p.exists() {
            return p.to_path_buf();
        }
    }
    if fallback.exists() {
        return fallback.to_path_buf();
    }
    if let Some(parent) = primary.and_then(|p| p.parent()) {
        if parent.exists() {
            return parent.to_path_buf();
        }
    }
    if let Some(parent) = fallback.parent() {
        let _ = fs::create_dir_all(parent);
        return parent.to_path_buf();
    }
    fallback.to_path_buf()
}

pub fn open_log_file() -> Result<String, String> {
    let primary = primary_audit_log_path();
    let fallback = fallback_audit_log_path();
    let target = resolve_open_target(primary.as_deref(), &fallback);
    let target_str = target.to_string_lossy().to_string();

    #[cfg(windows)]
    {
        use std::os::windows::process::CommandExt;
        std::process::Command::new("cmd")
            .args(["/C", "start", "", &target_str])
            .creation_flags(CREATE_NO_WINDOW)
            .spawn()
            .map_err(|e| format!("Nepodařilo se otevřít soubor audit logu: {e}"))?;
    }

    Ok(target_str)
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::time::Duration;

    fn unique_temp_dir(tag: &str) -> PathBuf {
        let nanos = SystemTime::now()
            .duration_since(UNIX_EPOCH)
            .unwrap()
            .as_nanos();
        let dir = std::env::temp_dir().join(format!("winget_updater_audit_test_{tag}_{nanos}"));
        fs::create_dir_all(&dir).unwrap();
        dir
    }

    fn sample_entry(pkg_id: &str, status: &str, ts: &str) -> AuditLogEntry {
        AuditLogEntry {
            timestamp: ts.to_string(),
            variant: VARIANT_TAURI.to_string(),
            action: "upgrade".to_string(),
            package_id: pkg_id.to_string(),
            package_name: format!("App {pkg_id}"),
            from_version: Some("1.0.0".to_string()),
            to_version: Some("2.0.0".to_string()),
            source: "winget".to_string(),
            status: status.to_string(),
            exit_code: if status == "succeeded" { 0 } else { 1 },
            duration_ms: 1234,
            error_message: if status == "failed" {
                Some("Install failed".to_string())
            } else {
                None
            },
        }
    }

    #[test]
    fn format_utc_timestamp_handles_epoch_and_leap_year() {
        assert_eq!(format_utc_timestamp(UNIX_EPOCH), "1970-01-01T00:00:00Z");

        // 2024-02-29T12:34:56Z = 1709210096
        let leap = UNIX_EPOCH + Duration::from_secs(1_709_210_096);
        assert_eq!(format_utc_timestamp(leap), "2024-02-29T12:34:56Z");

        // 2026-12-13T18:10:00Z = 1797185400
        let dec = UNIX_EPOCH + Duration::from_secs(1_797_185_400);
        assert_eq!(format_utc_timestamp(dec), "2026-12-13T18:10:00Z");
    }

    #[test]
    fn append_and_read_newest_first_with_camel_case_keys() {
        let dir = unique_temp_dir("roundtrip");
        let primary = dir.join(AUDIT_LOG_FILE_NAME);
        let fallback = dir.join("fallback.jsonl");

        let first = sample_entry("Vendor.First", "succeeded", "2026-12-13T18:00:00Z");
        let second = sample_entry("Vendor.Second", "failed", "2026-12-13T18:05:00Z");

        append_entry_with_paths(&first, Some(&primary), &fallback, DEFAULT_MAX_BYTES).unwrap();
        append_entry_with_paths(&second, Some(&primary), &fallback, DEFAULT_MAX_BYTES).unwrap();

        let raw = fs::read_to_string(&primary).unwrap();
        assert!(!raw.starts_with('\u{feff}'));
        assert_eq!(raw.lines().count(), 2);
        assert!(raw.contains("\"packageId\":\"Vendor.First\""));
        assert!(raw.contains("\"packageName\":\"App Vendor.First\""));
        assert!(raw.contains("\"fromVersion\":\"1.0.0\""));
        assert!(raw.contains("\"toVersion\":\"2.0.0\""));
        assert!(raw.contains("\"exitCode\":0"));
        assert!(raw.contains("\"durationMs\":1234"));
        assert!(raw.contains("\"errorMessage\":\"Install failed\""));

        let entries = read_entries_with_paths(Some(&primary), &fallback);
        assert_eq!(entries.len(), 2);
        assert_eq!(entries[0], second);
        assert_eq!(entries[1], first);

        let _ = fs::remove_dir_all(&dir);
    }

    #[test]
    fn read_ignores_blank_and_corrupted_lines() {
        let dir = unique_temp_dir("corrupted");
        let path = dir.join(AUDIT_LOG_FILE_NAME);

        let valid1 = sample_entry("Vendor.One", "succeeded", "2026-12-13T18:00:00Z");
        let valid2 = sample_entry("Vendor.Two", "cancelled", "2026-12-13T18:10:00Z");
        let line1 = serde_json::to_string(&valid1).unwrap();
        let line2 = serde_json::to_string(&valid2).unwrap();

        let content = format!("\n{line1}\n{{not valid json\n   \n{line2}\n[1,2,3]\n");
        fs::write(&path, content).unwrap();

        let entries = read_entries_from_path(&path);
        assert_eq!(entries.len(), 2);
        assert_eq!(entries[0], valid2);
        assert_eq!(entries[1], valid1);

        let _ = fs::remove_dir_all(&dir);
    }

    #[test]
    fn rotates_file_when_exceeding_max_bytes() {
        let dir = unique_temp_dir("rotate");
        let primary = dir.join(AUDIT_LOG_FILE_NAME);
        let rotated = dir.join(AUDIT_LOG_ROTATED_FILE_NAME);

        let first = sample_entry("Vendor.Old", "succeeded", "2026-12-13T18:00:00Z");
        let second = sample_entry("Vendor.New", "succeeded", "2026-12-13T18:01:00Z");
        let third = sample_entry("Vendor.Newest", "succeeded", "2026-12-13T18:02:00Z");

        // Small threshold (100 bytes) so every subsequent append triggers rotation
        append_entry_to_path(&primary, &first, 100).unwrap();
        assert!(primary.exists());
        assert!(!rotated.exists());

        append_entry_to_path(&primary, &second, 100).unwrap();
        assert!(primary.exists());
        assert!(rotated.exists());

        let rotated_entries = read_entries_from_path(&rotated);
        assert_eq!(rotated_entries, vec![first]);

        let active_entries = read_entries_from_path(&primary);
        assert_eq!(active_entries, vec![second.clone()]);

        // Third append overwrites existing .1 file cleanly on Windows
        append_entry_to_path(&primary, &third, 100).unwrap();
        assert_eq!(read_entries_from_path(&rotated), vec![second]);
        assert_eq!(read_entries_from_path(&primary), vec![third]);

        let _ = fs::remove_dir_all(&dir);
    }
}
