use crate::audit::{self, AuditLogEntry, VARIANT_TAURI};
use crate::parser::{
    is_noisy_progress_line, parse_pin_list, parse_upgrade_list, sanitize_line, WingetPackage,
    WingetPin,
};
use serde::{Deserialize, Serialize};
use std::collections::HashMap;
use std::process::Stdio;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::Arc;
use std::time::Instant;
use tauri::{AppHandle, Emitter};
use tokio::io::{AsyncBufReadExt, BufReader};
use tokio::process::Command;
use tokio::sync::Mutex;

#[cfg(windows)]
const CREATE_NO_WINDOW: u32 = 0x0800_0000;

const EXIT_CODE_UPDATE_NOT_APPLICABLE: i32 = -1978335189; // 0x8A15002B

#[derive(Debug, Clone, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct UpgradeOptions {
    pub silent: bool,
    pub accept_package_agreements: bool,
    pub include_unknown: bool,
}

#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct PackageUpgradeResult {
    pub success: bool,
    pub exit_code: i32,
    pub error_message: Option<String>,
}

#[derive(Default)]
pub struct ProcessState {
    pub active_pid: Arc<Mutex<Option<u32>>>,
    pub cancelled: Arc<AtomicBool>,
}

fn emit_log(app: &AppHandle, message: &str) {
    let _ = app.emit("winget-log", message.to_string());
}

fn build_winget_command(args: &[String]) -> Command {
    let mut cmd = Command::new("winget");
    cmd.args(args)
        .stdout(Stdio::piped())
        .stderr(Stdio::piped())
        .stdin(Stdio::null());

    #[cfg(windows)]
    cmd.creation_flags(CREATE_NO_WINDOW);

    cmd
}

pub async fn get_pinned_packages(app: &AppHandle) -> Result<Vec<WingetPin>, String> {
    let args = vec![
        "pin".to_string(),
        "list".to_string(),
        "--disable-interactivity".to_string(),
    ];

    emit_log(app, &format!("> winget {}", args.join(" ")));

    let output = build_winget_command(&args)
        .output()
        .await
        .map_err(|e| format!("Nepodařilo se spustit winget pin list: {e}"))?;

    let stdout = String::from_utf8_lossy(&output.stdout);
    let pins = parse_pin_list(&stdout);
    Ok(pins)
}

pub async fn get_available_upgrades(
    app: &AppHandle,
    include_unknown: bool,
) -> Result<Vec<WingetPackage>, String> {
    let mut args = vec![
        "upgrade".to_string(),
        "--accept-source-agreements".to_string(),
        "--disable-interactivity".to_string(),
        "--include-pinned".to_string(),
    ];

    if include_unknown {
        args.push("--include-unknown".to_string());
    }

    emit_log(app, &format!("> winget {}", args.join(" ")));

    let output = build_winget_command(&args)
        .output()
        .await
        .map_err(|e| format!("Nepodařilo se spustit winget: {e}"))?;

    let stdout = String::from_utf8_lossy(&output.stdout);
    let mut packages = parse_upgrade_list(&stdout);

    let pins = get_pinned_packages(app).await.unwrap_or_default();
    if !pins.is_empty() {
        let pin_map: HashMap<String, WingetPin> = pins
            .into_iter()
            .map(|pin| (pin.id.to_lowercase(), pin))
            .collect();

        for pkg in &mut packages {
            if let Some(pin) = pin_map.get(&pkg.id.to_lowercase()) {
                pkg.is_pinned = true;
                pkg.pin_type = Some(pin.pin_type.clone());
            }
        }
    }

    let pinned_count = packages.iter().filter(|p| p.is_pinned).count();
    emit_log(
        app,
        &format!(
            "Nalezeno dostupných aktualizací: {} (připnutých: {})",
            packages.len(),
            pinned_count
        ),
    );

    Ok(packages)
}

pub async fn pin_package(
    app: &AppHandle,
    id: String,
    source: Option<String>,
    package_name: Option<String>,
) -> Result<(), String> {
    let started = Instant::now();
    let source_str = source
        .as_deref()
        .map(str::trim)
        .filter(|s| !s.is_empty())
        .unwrap_or("winget")
        .to_string();
    let display_name = package_name
        .filter(|s| !s.trim().is_empty())
        .unwrap_or_else(|| id.clone());

    let mut args = vec![
        "pin".to_string(),
        "add".to_string(),
        "--id".to_string(),
        id.clone(),
        "--exact".to_string(),
        "--accept-source-agreements".to_string(),
        "--disable-interactivity".to_string(),
    ];

    if let Some(src) = source.filter(|s| !s.trim().is_empty()) {
        args.push("--source".to_string());
        args.push(src);
    }

    emit_log(app, &format!("> winget {}", args.join(" ")));

    let output = match build_winget_command(&args).output().await {
        Ok(out) => out,
        Err(e) => {
            let err = format!("Nepodařilo se spustit winget pin add: {e}");
            let _ = audit::append_entry(&AuditLogEntry {
                timestamp: audit::now_utc_iso(),
                variant: VARIANT_TAURI.to_string(),
                action: "pin".to_string(),
                package_id: id,
                package_name: display_name,
                from_version: None,
                to_version: None,
                source: source_str,
                status: "failed".to_string(),
                exit_code: -1,
                duration_ms: started.elapsed().as_millis() as u64,
                error_message: Some(err.clone()),
            });
            return Err(err);
        }
    };

    let stdout = String::from_utf8_lossy(&output.stdout);
    let stderr = String::from_utf8_lossy(&output.stderr);
    for raw in stdout.lines().chain(stderr.lines()) {
        let cleaned = sanitize_line(raw);
        if !is_noisy_progress_line(&cleaned) {
            emit_log(app, &cleaned);
        }
    }

    let duration_ms = started.elapsed().as_millis() as u64;
    if output.status.success() {
        emit_log(app, &format!("📌 Balíček {id} byl připnut (ignorován)."));
        let _ = audit::append_entry(&AuditLogEntry {
            timestamp: audit::now_utc_iso(),
            variant: VARIANT_TAURI.to_string(),
            action: "pin".to_string(),
            package_id: id,
            package_name: display_name,
            from_version: None,
            to_version: None,
            source: source_str,
            status: "succeeded".to_string(),
            exit_code: 0,
            duration_ms,
            error_message: None,
        });
        Ok(())
    } else {
        let code = output.status.code().unwrap_or(-1);
        let err = format!("Nepodařilo se připnout balíček {id} (kód {code}).");
        let _ = audit::append_entry(&AuditLogEntry {
            timestamp: audit::now_utc_iso(),
            variant: VARIANT_TAURI.to_string(),
            action: "pin".to_string(),
            package_id: id,
            package_name: display_name,
            from_version: None,
            to_version: None,
            source: source_str,
            status: "failed".to_string(),
            exit_code: code,
            duration_ms,
            error_message: Some(err.clone()),
        });
        Err(err)
    }
}

pub async fn unpin_package(
    app: &AppHandle,
    id: String,
    source: Option<String>,
    package_name: Option<String>,
) -> Result<(), String> {
    let started = Instant::now();
    let source_str = source
        .as_deref()
        .map(str::trim)
        .filter(|s| !s.is_empty())
        .unwrap_or("winget")
        .to_string();
    let display_name = package_name
        .filter(|s| !s.trim().is_empty())
        .unwrap_or_else(|| id.clone());

    let mut args = vec![
        "pin".to_string(),
        "remove".to_string(),
        "--id".to_string(),
        id.clone(),
        "--exact".to_string(),
        "--accept-source-agreements".to_string(),
        "--disable-interactivity".to_string(),
    ];

    if let Some(src) = source.filter(|s| !s.trim().is_empty()) {
        args.push("--source".to_string());
        args.push(src);
    }

    emit_log(app, &format!("> winget {}", args.join(" ")));

    let output = match build_winget_command(&args).output().await {
        Ok(out) => out,
        Err(e) => {
            let err = format!("Nepodařilo se spustit winget pin remove: {e}");
            let _ = audit::append_entry(&AuditLogEntry {
                timestamp: audit::now_utc_iso(),
                variant: VARIANT_TAURI.to_string(),
                action: "unpin".to_string(),
                package_id: id,
                package_name: display_name,
                from_version: None,
                to_version: None,
                source: source_str,
                status: "failed".to_string(),
                exit_code: -1,
                duration_ms: started.elapsed().as_millis() as u64,
                error_message: Some(err.clone()),
            });
            return Err(err);
        }
    };

    let stdout = String::from_utf8_lossy(&output.stdout);
    let stderr = String::from_utf8_lossy(&output.stderr);
    for raw in stdout.lines().chain(stderr.lines()) {
        let cleaned = sanitize_line(raw);
        if !is_noisy_progress_line(&cleaned) {
            emit_log(app, &cleaned);
        }
    }

    let duration_ms = started.elapsed().as_millis() as u64;
    if output.status.success() {
        emit_log(app, &format!("✓ Připnutí balíčku {id} bylo odebráno."));
        let _ = audit::append_entry(&AuditLogEntry {
            timestamp: audit::now_utc_iso(),
            variant: VARIANT_TAURI.to_string(),
            action: "unpin".to_string(),
            package_id: id,
            package_name: display_name,
            from_version: None,
            to_version: None,
            source: source_str,
            status: "succeeded".to_string(),
            exit_code: 0,
            duration_ms,
            error_message: None,
        });
        Ok(())
    } else {
        let code = output.status.code().unwrap_or(-1);
        let err = format!("Nepodařilo se odepnout balíček {id} (kód {code}).");
        let _ = audit::append_entry(&AuditLogEntry {
            timestamp: audit::now_utc_iso(),
            variant: VARIANT_TAURI.to_string(),
            action: "unpin".to_string(),
            package_id: id,
            package_name: display_name,
            from_version: None,
            to_version: None,
            source: source_str,
            status: "failed".to_string(),
            exit_code: code,
            duration_ms,
            error_message: Some(err.clone()),
        });
        Err(err)
    }
}

pub async fn upgrade_package(
    app: &AppHandle,
    state: &ProcessState,
    pkg: WingetPackage,
    options: UpgradeOptions,
) -> Result<PackageUpgradeResult, String> {
    state.cancelled.store(false, Ordering::SeqCst);
    let started = Instant::now();
    let source_str = if pkg.source.trim().is_empty() {
        "winget".to_string()
    } else {
        pkg.source.clone()
    };

    let mut args = vec![
        "upgrade".to_string(),
        "--id".to_string(),
        pkg.id.clone(),
        "--exact".to_string(),
        "--accept-source-agreements".to_string(),
        "--disable-interactivity".to_string(),
    ];

    if !pkg.source.trim().is_empty() {
        args.push("--source".to_string());
        args.push(pkg.source.clone());
    }
    if options.silent {
        args.push("--silent".to_string());
    }
    if options.accept_package_agreements {
        args.push("--accept-package-agreements".to_string());
    }
    if options.include_unknown {
        args.push("--include-unknown".to_string());
    }

    emit_log(app, "────────────────────────────────────────────────────────────");
    emit_log(
        app,
        &format!(
            "▶ {} ({}): {} → {}",
            pkg.name, pkg.id, pkg.current_version, pkg.available_version
        ),
    );
    emit_log(app, &format!("> winget {}", args.join(" ")));

    let mut child = match build_winget_command(&args).spawn() {
        Ok(c) => c,
        Err(e) => {
            let err = format!("Nepodařilo se spustit winget: {e}");
            let _ = audit::append_entry(&AuditLogEntry {
                timestamp: audit::now_utc_iso(),
                variant: VARIANT_TAURI.to_string(),
                action: "upgrade".to_string(),
                package_id: pkg.id.clone(),
                package_name: pkg.name.clone(),
                from_version: Some(pkg.current_version.clone()),
                to_version: Some(pkg.available_version.clone()),
                source: source_str,
                status: "failed".to_string(),
                exit_code: -1,
                duration_ms: started.elapsed().as_millis() as u64,
                error_message: Some(err.clone()),
            });
            return Err(err);
        }
    };

    {
        let mut pid_guard = state.active_pid.lock().await;
        *pid_guard = child.id();
    }

    let stdout = child.stdout.take();
    let stderr = child.stderr.take();
    let last_line = Arc::new(Mutex::new(None::<String>));

    let app_out = app.clone();
    let last_out = last_line.clone();
    let stdout_task = tokio::spawn(async move {
        if let Some(out) = stdout {
            let mut reader = BufReader::new(out).lines();
            while let Ok(Some(raw)) = reader.next_line().await {
                let cleaned = sanitize_line(&raw);
                if !is_noisy_progress_line(&cleaned) {
                    *last_out.lock().await = Some(cleaned.clone());
                    emit_log(&app_out, &cleaned);
                }
            }
        }
    });

    let app_err = app.clone();
    let last_err = last_line.clone();
    let stderr_task = tokio::spawn(async move {
        if let Some(err) = stderr {
            let mut reader = BufReader::new(err).lines();
            while let Ok(Some(raw)) = reader.next_line().await {
                let cleaned = sanitize_line(&raw);
                if !is_noisy_progress_line(&cleaned) {
                    *last_err.lock().await = Some(cleaned.clone());
                    emit_log(&app_err, &format!("[stderr] {cleaned}"));
                }
            }
        }
    });

    let status = match child.wait().await {
        Ok(s) => s,
        Err(e) => {
            {
                let mut pid_guard = state.active_pid.lock().await;
                *pid_guard = None;
            }
            let err = format!("Chyba při čekání na proces winget: {e}");
            let _ = audit::append_entry(&AuditLogEntry {
                timestamp: audit::now_utc_iso(),
                variant: VARIANT_TAURI.to_string(),
                action: "upgrade".to_string(),
                package_id: pkg.id.clone(),
                package_name: pkg.name.clone(),
                from_version: Some(pkg.current_version.clone()),
                to_version: Some(pkg.available_version.clone()),
                source: source_str,
                status: "failed".to_string(),
                exit_code: -1,
                duration_ms: started.elapsed().as_millis() as u64,
                error_message: Some(err.clone()),
            });
            return Err(err);
        }
    };

    let _ = tokio::join!(stdout_task, stderr_task);

    {
        let mut pid_guard = state.active_pid.lock().await;
        *pid_guard = None;
    }

    let exit_code = status.code().unwrap_or(-1);
    let duration_ms = started.elapsed().as_millis() as u64;
    let was_cancelled = state.cancelled.load(Ordering::SeqCst);

    if was_cancelled {
        let cancel_msg = "Zrušeno uživatelem".to_string();
        let _ = audit::append_entry(&AuditLogEntry {
            timestamp: audit::now_utc_iso(),
            variant: VARIANT_TAURI.to_string(),
            action: "upgrade".to_string(),
            package_id: pkg.id.clone(),
            package_name: pkg.name.clone(),
            from_version: Some(pkg.current_version.clone()),
            to_version: Some(pkg.available_version.clone()),
            source: source_str,
            status: "cancelled".to_string(),
            exit_code,
            duration_ms,
            error_message: Some(cancel_msg.clone()),
        });
        return Ok(PackageUpgradeResult {
            success: false,
            exit_code,
            error_message: Some(cancel_msg),
        });
    }

    if exit_code == 0 {
        emit_log(app, &format!("✓ {} úspěšně aktualizováno.", pkg.name));
        let _ = audit::append_entry(&AuditLogEntry {
            timestamp: audit::now_utc_iso(),
            variant: VARIANT_TAURI.to_string(),
            action: "upgrade".to_string(),
            package_id: pkg.id.clone(),
            package_name: pkg.name.clone(),
            from_version: Some(pkg.current_version.clone()),
            to_version: Some(pkg.available_version.clone()),
            source: source_str,
            status: "succeeded".to_string(),
            exit_code: 0,
            duration_ms,
            error_message: None,
        });
        return Ok(PackageUpgradeResult {
            success: true,
            exit_code: 0,
            error_message: None,
        });
    }

    let last_meaningful = last_line.lock().await.clone();
    let error_message = if exit_code == EXIT_CODE_UPDATE_NOT_APPLICABLE {
        "Instalační balíček není pro tento systém použitelný nebo je již aktuální.".to_string()
    } else {
        last_meaningful.unwrap_or_else(|| format!("Proces winget skončil s kódem {exit_code}."))
    };

    emit_log(
        app,
        &format!("✗ {} selhalo (kód {exit_code}): {error_message}", pkg.name),
    );

    let _ = audit::append_entry(&AuditLogEntry {
        timestamp: audit::now_utc_iso(),
        variant: VARIANT_TAURI.to_string(),
        action: "upgrade".to_string(),
        package_id: pkg.id.clone(),
        package_name: pkg.name.clone(),
        from_version: Some(pkg.current_version.clone()),
        to_version: Some(pkg.available_version.clone()),
        source: source_str,
        status: "failed".to_string(),
        exit_code,
        duration_ms,
        error_message: Some(error_message.clone()),
    });

    Ok(PackageUpgradeResult {
        success: false,
        exit_code,
        error_message: Some(error_message),
    })
}

pub async fn cancel_active_process(state: &ProcessState) -> Result<(), String> {
    state.cancelled.store(true, Ordering::SeqCst);
    let pid_opt = { *state.active_pid.lock().await };
    if let Some(pid) = pid_opt {
        #[cfg(windows)]
        {
            let _ = Command::new("taskkill")
                .args(["/PID", &pid.to_string(), "/T", "/F"])
                .creation_flags(CREATE_NO_WINDOW)
                .status()
                .await;
        }
    }
    Ok(())
}
