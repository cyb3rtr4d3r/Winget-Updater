use crate::parser::{is_noisy_progress_line, parse_upgrade_list, sanitize_line, WingetPackage};
use serde::{Deserialize, Serialize};
use std::process::Stdio;
use std::sync::Arc;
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

pub async fn get_available_upgrades(
    app: &AppHandle,
    include_unknown: bool,
) -> Result<Vec<WingetPackage>, String> {
    let mut args = vec![
        "upgrade".to_string(),
        "--accept-source-agreements".to_string(),
        "--disable-interactivity".to_string(),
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
    let packages = parse_upgrade_list(&stdout);

    emit_log(
        app,
        &format!("Nalezeno dostupných aktualizací: {}", packages.len()),
    );

    Ok(packages)
}

pub async fn upgrade_package(
    app: &AppHandle,
    state: &ProcessState,
    pkg: WingetPackage,
    options: UpgradeOptions,
) -> Result<PackageUpgradeResult, String> {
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

    let mut child = build_winget_command(&args)
        .spawn()
        .map_err(|e| format!("Nepodařilo se spustit winget: {e}"))?;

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

    let status = child
        .wait()
        .await
        .map_err(|e| format!("Chyba při čekání na proces winget: {e}"))?;

    let _ = tokio::join!(stdout_task, stderr_task);

    {
        let mut pid_guard = state.active_pid.lock().await;
        *pid_guard = None;
    }

    let exit_code = status.code().unwrap_or(-1);
    if exit_code == 0 {
        emit_log(app, &format!("✓ {} úspěšně aktualizováno.", pkg.name));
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

    Ok(PackageUpgradeResult {
        success: false,
        exit_code,
        error_message: Some(error_message),
    })
}

pub async fn cancel_active_process(state: &ProcessState) -> Result<(), String> {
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
