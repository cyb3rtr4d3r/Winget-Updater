import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { invoke } from "@tauri-apps/api/core";
import { listen } from "@tauri-apps/api/event";
import appIcon from "./assets/app-icon.png";
import {
  ArrowDown,
  ArrowUp,
  CheckCircle2,
  ChevronDown,
  ChevronRight,
  Copy,
  Download,
  ExternalLink,
  History,
  Loader2,
  Moon,
  Pin,
  PinOff,
  RefreshCw,
  RotateCcw,
  Search,
  Square,
  Sun,
  Terminal,
  Trash2,
  X,
} from "lucide-react";
import type {
  AppSettings,
  AuditLogEntry,
  PackageRow,
  PackageStatus,
  PackageUpgradeResult,
  SortColumn,
  ThemePreference,
  UpgradeOptions,
  WingetPackage,
} from "./types";

const STATUS_LABELS: Record<PackageStatus, string> = {
  pending: "Připraveno",
  queued: "Ve frontě",
  running: "Aktualizuje se…",
  succeeded: "Hotovo",
  failed: "Chyba",
  cancelled: "Zrušeno",
};

const STATUS_ORDER: Record<PackageStatus, number> = {
  running: 0,
  failed: 1,
  queued: 2,
  pending: 3,
  cancelled: 4,
  succeeded: 5,
};

const AUDIT_ACTION_LABELS: Record<string, string> = {
  upgrade: "Aktualizace",
  pin: "Připnutí",
  unpin: "Odepnutí",
};

const AUDIT_STATUS_LABELS: Record<string, string> = {
  succeeded: "Úspěšné",
  failed: "Neúspěšné",
  cancelled: "Zrušené",
};

type HistoryStatusFilter = "all" | "succeeded" | "failed" | "cancelled";

function formatLocalTimestamp(iso: string): string {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return iso;
  return date.toLocaleString("cs-CZ", {
    day: "2-digit",
    month: "2-digit",
    year: "numeric",
    hour: "2-digit",
    minute: "2-digit",
    second: "2-digit",
  });
}

function formatDuration(ms: number): string {
  if (!Number.isFinite(ms) || ms < 0) return "—";
  if (ms < 1000) return `${Math.round(ms)} ms`;
  if (ms < 60_000) return `${(ms / 1000).toFixed(1)} s`;
  const mins = Math.floor(ms / 60_000);
  const secs = Math.round((ms % 60_000) / 1000);
  return `${mins} m ${secs} s`;
}

function resolveTheme(pref: ThemePreference): "dark" | "light" {
  if (pref === "Dark") return "dark";
  if (pref === "Light") return "light";
  return window.matchMedia("(prefers-color-scheme: light)").matches ? "light" : "dark";
}

export default function App() {
  const [appVersion, setAppVersion] = useState("0.4.0");
  const [settingsLoaded, setSettingsLoaded] = useState(false);

  const [themePref, setThemePref] = useState<ThemePreference>("System");
  const [sortColumn, setSortColumn] = useState<SortColumn>("Name");
  const [sortDescending, setSortDescending] = useState(false);
  const [showPinned, setShowPinned] = useState(true);
  const [pinningId, setPinningId] = useState<string | null>(null);
  const [options, setOptions] = useState<UpgradeOptions>({
    silent: true,
    acceptPackageAgreements: true,
    includeUnknown: false,
  });

  const [packages, setPackages] = useState<PackageRow[]>([]);
  const [search, setSearch] = useState("");
  const [isLoading, setIsLoading] = useState(false);
  const [isUpdating, setIsUpdating] = useState(false);
  const [progress, setProgress] = useState(0);
  const [progressLabel, setProgressLabel] = useState("");
  const [statusMessage, setStatusMessage] = useState("Připraveno k načtení aktualizací.");
  const [errorMessage, setErrorMessage] = useState<string | null>(null);

  const [summary, setSummary] = useState<{
    succeeded: number;
    failed: number;
    cancelled: number;
  } | null>(null);

  const [contextMenu, setContextMenu] = useState<{
    x: number;
    y: number;
    pkg: PackageRow;
  } | null>(null);

  const [logExpanded, setLogExpanded] = useState(false);
  const [logs, setLogs] = useState<string[]>([]);
  const logRef = useRef<HTMLPreElement | null>(null);
  const cancelRequestedRef = useRef(false);

  const [historyOpen, setHistoryOpen] = useState(false);
  const [historyEntries, setHistoryEntries] = useState<AuditLogEntry[]>([]);
  const [historyLoading, setHistoryLoading] = useState(false);
  const [historyError, setHistoryError] = useState<string | null>(null);
  const [historySearch, setHistorySearch] = useState("");
  const [historyStatusFilter, setHistoryStatusFilter] =
    useState<HistoryStatusFilter>("all");

  const effectiveTheme = resolveTheme(themePref);

  const appendLog = useCallback((line: string) => {
    const now = new Date();
    const ts = now.toTimeString().slice(0, 8);
    setLogs((prev) => [...prev, `[${ts}] ${line}`]);
  }, []);

  // Load persisted portable settings & app version on mount
  useEffect(() => {
    void (async () => {
      try {
        const [saved, ver] = await Promise.all([
          invoke<AppSettings>("load_settings"),
          invoke<string>("get_app_version"),
        ]);
        setAppVersion(ver);
        setOptions({
          silent: saved.useSilent,
          acceptPackageAgreements: saved.acceptPackageAgreements,
          includeUnknown: saved.includeUnknown,
        });
        setThemePref(saved.themePreference ?? "System");
        setSortColumn(
          saved.sortColumn === "Source" || saved.sortColumn === "Status"
            ? saved.sortColumn
            : "Name"
        );
        setSortDescending(Boolean(saved.sortDescending));
        setShowPinned(saved.showPinned ?? true);
      } catch {
        // Fallback to defaults if running outside Tauri
      } finally {
        setSettingsLoaded(true);
      }
    })();
  }, []);

  // Persist portable settings whenever preferences change
  useEffect(() => {
    if (!settingsLoaded) return;
    const payload: AppSettings = {
      useSilent: options.silent,
      acceptPackageAgreements: options.acceptPackageAgreements,
      includeUnknown: options.includeUnknown,
      themePreference: themePref,
      windowWidth: null,
      windowHeight: null,
      windowLeft: null,
      windowTop: null,
      isWindowMaximized: false,
      sortColumn,
      sortDescending,
      showPinned,
    };
    void invoke("save_settings", { newSettings: payload }).catch(() => {});
  }, [settingsLoaded, options, themePref, sortColumn, sortDescending, showPinned]);

  useEffect(() => {
    document.documentElement.dataset.theme = effectiveTheme;
  }, [effectiveTheme]);

  useEffect(() => {
    if (logRef.current) {
      logRef.current.scrollTop = logRef.current.scrollHeight;
    }
  }, [logs, logExpanded]);

  useEffect(() => {
    const unlistenPromise = listen<string>("winget-log", (event) => {
      appendLog(event.payload);
    });
    return () => {
      void unlistenPromise.then((unlisten) => unlisten());
    };
  }, [appendLog]);

  // Close context menu on click or Escape
  useEffect(() => {
    if (!contextMenu) return;
    const close = () => setContextMenu(null);
    const onKey = (e: KeyboardEvent) => {
      if (e.key === "Escape") close();
    };
    window.addEventListener("click", close);
    window.addEventListener("keydown", onKey);
    return () => {
      window.removeEventListener("click", close);
      window.removeEventListener("keydown", onKey);
    };
  }, [contextMenu]);

  // Close history modal on Escape
  useEffect(() => {
    if (!historyOpen) return;
    const onKey = (e: KeyboardEvent) => {
      if (e.key === "Escape") setHistoryOpen(false);
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [historyOpen]);

  const loadHistory = useCallback(async () => {
    setHistoryLoading(true);
    setHistoryError(null);
    try {
      const entries = await invoke<AuditLogEntry[]>("get_audit_log");
      setHistoryEntries(entries);
    } catch (err) {
      const msg = err instanceof Error ? err.message : String(err);
      setHistoryError(msg);
    } finally {
      setHistoryLoading(false);
    }
  }, []);

  const openHistoryModal = async () => {
    setHistoryOpen(true);
    await loadHistory();
  };

  const handleOpenAuditLogFile = async () => {
    try {
      await invoke<string>("open_audit_log_file");
    } catch (err) {
      const msg = err instanceof Error ? err.message : String(err);
      setHistoryError(msg);
    }
  };

  const filteredHistoryEntries = useMemo(() => {
    const q = historySearch.trim().toLowerCase();
    return historyEntries.filter((entry) => {
      if (
        historyStatusFilter !== "all" &&
        entry.status !== historyStatusFilter
      ) {
        return false;
      }
      if (!q) return true;
      return (
        entry.packageName.toLowerCase().includes(q) ||
        entry.packageId.toLowerCase().includes(q) ||
        entry.source.toLowerCase().includes(q) ||
        entry.variant.toLowerCase().includes(q) ||
        entry.action.toLowerCase().includes(q) ||
        (entry.errorMessage?.toLowerCase().includes(q) ?? false)
      );
    });
  }, [historyEntries, historySearch, historyStatusFilter]);

  const loadUpgrades = useCallback(
    async (includeUnknown: boolean) => {
      setIsLoading(true);
      setErrorMessage(null);
      setSummary(null);
      setProgress(0);
      setProgressLabel("Vyhledávám dostupné aktualizace přes winget…");
      setStatusMessage("Vyhledávám dostupné aktualizace…");

      try {
        const list = await invoke<WingetPackage[]>("get_available_upgrades", {
          includeUnknown,
        });

        setPackages(
          list.map((pkg) => ({
            ...pkg,
            selected: !pkg.isPinned,
            status: "pending",
            statusDetail: "",
          }))
        );

        const pinnedTotal = list.filter((p) => p.isPinned).length;
        setStatusMessage(
          list.length === 0
            ? "Všechny sledované aplikace jsou aktuální."
            : pinnedTotal > 0
              ? `Nalezeno dostupných aktualizací: ${list.length} (${pinnedTotal} připnuto)`
              : `Nalezeno dostupných aktualizací: ${list.length}`
        );
      } catch (err) {
        const msg = err instanceof Error ? err.message : String(err);
        setErrorMessage(msg);
        setStatusMessage("Chyba při načítání aktualizací.");
        appendLog(`CHYBA: ${msg}`);
      } finally {
        setIsLoading(false);
        setProgressLabel("");
      }
    },
    [appendLog]
  );

  useEffect(() => {
    if (!settingsLoaded) return;
    void loadUpgrades(options.includeUnknown);
  }, [settingsLoaded, loadUpgrades, options.includeUnknown]);

  const filteredAndSortedPackages = useMemo(() => {
    const q = search.trim().toLowerCase();
    const visible = showPinned ? packages : packages.filter((p) => !p.isPinned);
    const filtered = q
      ? visible.filter(
          (p) =>
            p.name.toLowerCase().includes(q) ||
            p.id.toLowerCase().includes(q) ||
            p.source.toLowerCase().includes(q) ||
            (p.isPinned && ("připnuto".includes(q) || "pinned".includes(q)))
        )
      : [...visible];

    const dir = sortDescending ? -1 : 1;
    filtered.sort((a, b) => {
      let cmp = 0;
      if (sortColumn === "Source") {
        cmp = (a.source || "winget").localeCompare(b.source || "winget", "cs");
      } else if (sortColumn === "Status") {
        cmp = STATUS_ORDER[a.status] - STATUS_ORDER[b.status];
      }
      if (cmp === 0) {
        cmp = a.name.localeCompare(b.name, "cs", { sensitivity: "base" });
      }
      return cmp * dir;
    });

    return filtered;
  }, [packages, search, sortColumn, sortDescending, showPinned]);

  const pinnedCount = useMemo(
    () => packages.filter((p) => p.isPinned).length,
    [packages]
  );

  const unpinnedCount = packages.length - pinnedCount;

  const selectedCount = useMemo(
    () => packages.filter((p) => p.selected && !p.isPinned).length,
    [packages]
  );

  const isBusy = isLoading || isUpdating || pinningId !== null;

  const handleSort = (col: SortColumn) => {
    if (sortColumn === col) {
      setSortDescending((d) => !d);
    } else {
      setSortColumn(col);
      setSortDescending(false);
    }
  };

  const renderSortIcon = (col: SortColumn) => {
    if (sortColumn !== col) return null;
    return sortDescending ? <ArrowDown size={13} /> : <ArrowUp size={13} />;
  };

  const toggleSelect = (id: string) => {
    if (isBusy) return;
    setPackages((prev) =>
      prev.map((p) =>
        p.id === id && !p.isPinned ? { ...p, selected: !p.selected } : p
      )
    );
  };

  const setAllSelected = (selected: boolean) => {
    if (isBusy) return;
    setPackages((prev) =>
      prev.map((p) => ({ ...p, selected: selected && !p.isPinned }))
    );
  };

  const handleTogglePin = async (pkg: PackageRow) => {
    if (isBusy) return;
    setPinningId(pkg.id);
    setErrorMessage(null);

    try {
      if (pkg.isPinned) {
        await invoke("unpin_package", {
          id: pkg.id,
          source: pkg.source || null,
          packageName: pkg.name,
        });
        setPackages((prev) =>
          prev.map((p) =>
            p.id === pkg.id
              ? { ...p, isPinned: false, pinType: null, selected: true }
              : p
          )
        );
        setStatusMessage(`Připnutí balíčku ${pkg.name} bylo odebráno.`);
      } else {
        await invoke("pin_package", {
          id: pkg.id,
          source: pkg.source || null,
          packageName: pkg.name,
        });
        setPackages((prev) =>
          prev.map((p) =>
            p.id === pkg.id
              ? { ...p, isPinned: true, pinType: "Pinning", selected: false }
              : p
          )
        );
        setStatusMessage(`Balíček ${pkg.name} byl připnut (ignorován).`);
      }
    } catch (err) {
      const msg = err instanceof Error ? err.message : String(err);
      setErrorMessage(msg);
      appendLog(`CHYBA: ${msg}`);
    } finally {
      setPinningId(null);
    }
  };

  const runBatch = async (targets: PackageRow[]) => {
    if (targets.length === 0 || isBusy) return;

    cancelRequestedRef.current = false;
    setIsUpdating(true);
    setErrorMessage(null);
    setSummary(null);
    setProgress(0);

    const targetIds = new Set(targets.map((t) => t.id));
    setPackages((prev) =>
      prev.map((p) =>
        targetIds.has(p.id)
          ? { ...p, status: "queued", statusDetail: "" }
          : p
      )
    );

    let succeeded = 0;
    let failed = 0;
    let cancelled = 0;
    let completed = 0;

    appendLog(`Spouštím aktualizaci ${targets.length} balíčků…`);

    for (const pkg of targets) {
      if (cancelRequestedRef.current) {
        cancelled++;
        setPackages((prev) =>
          prev.map((p) =>
            p.id === pkg.id
              ? { ...p, status: "cancelled", statusDetail: "Zrušeno uživatelem" }
              : p
          )
        );
        void invoke("record_audit_entry", {
          entry: {
            timestamp: "",
            variant: "tauri",
            action: "upgrade",
            packageId: pkg.id,
            packageName: pkg.name,
            fromVersion: pkg.currentVersion,
            toVersion: pkg.availableVersion,
            source: pkg.source || "winget",
            status: "cancelled",
            exitCode: -1,
            durationMs: 0,
            errorMessage: "Zrušeno uživatelem",
          },
        }).catch(() => {});
        continue;
      }

      setPackages((prev) =>
        prev.map((p) => (p.id === pkg.id ? { ...p, status: "running" } : p))
      );
      const label = `${completed + 1} / ${targets.length} — Aktualizuji ${pkg.name}…`;
      setProgressLabel(label);
      setStatusMessage(label);

      try {
        const result = await invoke<PackageUpgradeResult>("upgrade_package", {
          pkg: {
            name: pkg.name,
            id: pkg.id,
            currentVersion: pkg.currentVersion,
            availableVersion: pkg.availableVersion,
            source: pkg.source,
          },
          options,
        });

        if (cancelRequestedRef.current) {
          cancelled++;
          setPackages((prev) =>
            prev.map((p) =>
              p.id === pkg.id
                ? { ...p, status: "cancelled", statusDetail: "Zrušeno uživatelem" }
                : p
            )
          );
        } else if (result.success) {
          succeeded++;
          setPackages((prev) =>
            prev.map((p) =>
              p.id === pkg.id
                ? { ...p, status: "succeeded", selected: false, statusDetail: "" }
                : p
            )
          );
        } else {
          failed++;
          setPackages((prev) =>
            prev.map((p) =>
              p.id === pkg.id
                ? {
                    ...p,
                    status: "failed",
                    statusDetail:
                      result.errorMessage ?? `Chybový kód ${result.exitCode}`,
                  }
                : p
            )
          );
        }
      } catch (err) {
        const msg = err instanceof Error ? err.message : String(err);
        if (cancelRequestedRef.current) {
          cancelled++;
          setPackages((prev) =>
            prev.map((p) =>
              p.id === pkg.id
                ? { ...p, status: "cancelled", statusDetail: "Zrušeno uživatelem" }
                : p
            )
          );
        } else {
          failed++;
          setPackages((prev) =>
            prev.map((p) =>
              p.id === pkg.id
                ? { ...p, status: "failed", statusDetail: msg }
                : p
            )
          );
          appendLog(`✗ ${pkg.name}: ${msg}`);
        }
      }

      completed++;
      setProgress((completed / targets.length) * 100);
    }

    setIsUpdating(false);
    setSummary({ succeeded, failed, cancelled });
    const doneText = `Dokončeno: ${succeeded} úspěšných, ${failed} neúspěšných${
      cancelled > 0 ? `, ${cancelled} zrušených` : ""
    }`;
    setProgressLabel(doneText);
    setStatusMessage(doneText);
    appendLog(`=== Souhrn: ${doneText} ===`);
  };

  const handleUpgradeSelected = () => {
    void runBatch(packages.filter((p) => p.selected && !p.isPinned));
  };

  const handleUpgradeSingle = (pkg: PackageRow) => {
    void runBatch([pkg]);
  };

  const handleRetryFailed = () => {
    void runBatch(packages.filter((p) => p.status === "failed"));
  };

  const handleCancel = async () => {
    cancelRequestedRef.current = true;
    setStatusMessage("Zastavuji probíhající aktualizaci…");
    appendLog("Požadavek na zastavení operace…");
    try {
      await invoke("cancel_operation");
    } catch {
      // Ignore if already exited
    }
  };

  const copyText = (text: string, label: string) => {
    void navigator.clipboard.writeText(text);
    setStatusMessage(`${label} zkopírováno do schránky.`);
  };

  const upgradeButtonText =
    unpinnedCount === 0
      ? "Aktualizovat"
      : selectedCount === 0
        ? "Vyberte balíčky"
        : selectedCount === unpinnedCount
          ? `Aktualizovat vše (${unpinnedCount})`
          : `Aktualizovat vybrané (${selectedCount})`;

  return (
    <div className="app-shell">
      <header className="top-bar">
        <div className="title-group">
          <img src={appIcon} alt="Winget-Updater" className="app-logo" />
          <div>
            <div className="title-row">
              <h1>Winget-Updater</h1>
              <span className="version-pill">v{appVersion}</span>
            </div>
            <span className="subtitle">Tauri v2 • Rust + React</span>
          </div>
          <span className="count-pill">
            {selectedCount} / {unpinnedCount} vybráno
          </span>
          {pinnedCount > 0 && (
            <span
              className="pin-count-pill"
              title="Připnuté (ignorované) balíčky jsou vyloučeny z hromadné aktualizace"
            >
              <Pin size={12} /> {pinnedCount} připnuto
            </span>
          )}
        </div>

        <div className="actions-group">
          <div className="search-box">
            <Search size={15} />
            <input
              type="text"
              placeholder="Hledat název nebo ID…"
              value={search}
              disabled={isBusy}
              onChange={(e) => setSearch(e.target.value)}
            />
          </div>

          <button
            className="btn btn-secondary"
            disabled={isBusy}
            onClick={() => void loadUpgrades(options.includeUnknown)}
          >
            <RefreshCw size={15} className={isLoading ? "spin" : ""} />
            Obnovit
          </button>

          <button
            className="btn btn-secondary"
            title="Zobrazit historii aktualizací (audit log)"
            onClick={() => void openHistoryModal()}
          >
            <History size={15} />
            Historie
          </button>

          {!isUpdating ? (
            <button
              className="btn btn-primary"
              disabled={isBusy || selectedCount === 0}
              onClick={handleUpgradeSelected}
            >
              <Download size={15} />
              {upgradeButtonText}
            </button>
          ) : (
            <button className="btn btn-danger" onClick={() => void handleCancel()}>
              <Square size={14} />
              Zastavit
            </button>
          )}

          <button
            className="btn btn-icon"
            title="Přepnout světlý / tmavý motiv"
            onClick={() =>
              setThemePref(effectiveTheme === "dark" ? "Light" : "Dark")
            }
          >
            {effectiveTheme === "dark" ? <Sun size={16} /> : <Moon size={16} />}
          </button>
        </div>
      </header>

      <section className="card options-bar">
        <div className="toggles">
          <label className="checkbox-label">
            <input
              type="checkbox"
              checked={options.silent}
              disabled={isBusy}
              onChange={(e) =>
                setOptions((o) => ({ ...o, silent: e.target.checked }))
              }
            />
            <span>Tichá instalace (--silent)</span>
          </label>

          <label className="checkbox-label">
            <input
              type="checkbox"
              checked={options.acceptPackageAgreements}
              disabled={isBusy}
              onChange={(e) =>
                setOptions((o) => ({
                  ...o,
                  acceptPackageAgreements: e.target.checked,
                }))
              }
            />
            <span>Přijmout licence (--accept-package-agreements)</span>
          </label>

          <label className="checkbox-label">
            <input
              type="checkbox"
              checked={options.includeUnknown}
              disabled={isBusy}
              onChange={(e) =>
                setOptions((o) => ({ ...o, includeUnknown: e.target.checked }))
              }
            />
            <span>Zahrnout neznámé verze (--include-unknown)</span>
          </label>

          <label className="checkbox-label">
            <input
              type="checkbox"
              checked={showPinned}
              disabled={isBusy}
              onChange={(e) => setShowPinned(e.target.checked)}
            />
            <span>Zobrazit připnuté ({pinnedCount})</span>
          </label>
        </div>

        <div className="selection-links">
          <button
            className="btn-link"
            disabled={isBusy}
            onClick={() => setAllSelected(true)}
          >
            Vybrat vše
          </button>
          <button
            className="btn-link"
            disabled={isBusy}
            onClick={() => setAllSelected(false)}
          >
            Zrušit výběr
          </button>
        </div>
      </section>

      {(isLoading || isUpdating) && (
        <section className="card progress-card">
          <div className="progress-header">
            <span>{progressLabel}</span>
            {isUpdating && <strong>{Math.round(progress)} %</strong>}
          </div>
          <div className="progress-track">
            <div
              className={`progress-fill ${isLoading ? "indeterminate" : ""}`}
              style={isUpdating ? { width: `${progress}%` } : undefined}
            />
          </div>
        </section>
      )}

      {summary && !isUpdating && (
        <section className="card summary-card">
          <div className="summary-stats">
            <CheckCircle2 size={18} className="text-success" />
            <span>
              <strong>Souhrn:</strong>{" "}
              <span className="text-success">{summary.succeeded} úspěšných</span> •{" "}
              <span className="text-danger">{summary.failed} neúspěšných</span> •{" "}
              <span className="text-warning">{summary.cancelled} zrušených</span>
            </span>
          </div>

          {summary.failed > 0 && (
            <button className="btn btn-primary" onClick={handleRetryFailed}>
              <RotateCcw size={14} />
              Zopakovat neúspěšné ({summary.failed})
            </button>
          )}
        </section>
      )}

      {errorMessage && (
        <section className="card error-card">
          <strong>Chyba při komunikaci s winget:</strong> {errorMessage}
        </section>
      )}

      <main className="card table-card">
        <div className="table-head">
          <span />
          <button className="sort-header" onClick={() => handleSort("Name")}>
            Balíček {renderSortIcon("Name")}
          </button>
          <span>Verze (aktuální → nová)</span>
          <button className="sort-header" onClick={() => handleSort("Source")}>
            Zdroj {renderSortIcon("Source")}
          </button>
          <button
            className="sort-header align-right"
            onClick={() => handleSort("Status")}
          >
            Stav {renderSortIcon("Status")}
          </button>
          <span className="align-right">Akce</span>
        </div>

        <div className="table-body">
          {!isLoading && packages.length === 0 && !errorMessage ? (
            <div className="empty-state">
              <CheckCircle2 size={44} className="text-success" />
              <h2>Všechny aplikace jsou aktuální</h2>
              <p>Nebyla nalezena žádná dostupná aktualizace přes winget.</p>
            </div>
          ) : !isLoading && filteredAndSortedPackages.length === 0 && !errorMessage ? (
            <div className="empty-state">
              <Pin size={38} className="text-warning" />
              <h2>Žádné balíčky neodpovídají filtru</h2>
              <p>
                {!showPinned && pinnedCount > 0 && !search.trim()
                  ? `Všechny zbývající aktualizace (${pinnedCount}) jsou připnuté. Zapněte „Zobrazit připnuté“ pro jejich správu.`
                  : "Zkuste upravit hledaný výraz nebo přepínače zobrazení."}
              </p>
            </div>
          ) : (
            filteredAndSortedPackages.map((pkg) => (
              <div
                className={`table-row${pkg.isPinned ? " table-row-pinned" : ""}`}
                key={pkg.id}
                onContextMenu={(e) => {
                  e.preventDefault();
                  setContextMenu({ x: e.clientX, y: e.clientY, pkg });
                }}
              >
                <input
                  type="checkbox"
                  checked={pkg.selected && !pkg.isPinned}
                  disabled={isBusy || pkg.isPinned}
                  title={
                    pkg.isPinned
                      ? "Připnutý balíček je vyloučen z hromadné aktualizace"
                      : undefined
                  }
                  onChange={() => toggleSelect(pkg.id)}
                />

                <div className="pkg-info">
                  <div className="pkg-name-row">
                    <div className="pkg-name" title={pkg.name}>
                      {pkg.name}
                    </div>
                    {pkg.isPinned && (
                      <span
                        className="pin-badge"
                        title={`Připnuto (${pkg.pinType || "Pinning"}) — vyloučeno z hromadné aktualizace`}
                      >
                        <Pin size={11} /> Připnuto
                      </span>
                    )}
                  </div>
                  <div className="pkg-id" title={pkg.id}>
                    {pkg.id}
                  </div>
                </div>

                <div className="pkg-versions">
                  <span className="ver-old">{pkg.currentVersion}</span>
                  <span className="ver-arrow">→</span>
                  <span className="ver-new">{pkg.availableVersion}</span>
                </div>

                <div>
                  <span className="source-pill">{pkg.source || "winget"}</span>
                </div>

                <div className="status-cell" title={pkg.statusDetail}>
                  {pkg.status === "running" && (
                    <Loader2 size={15} className="spin" />
                  )}
                  <span className={`status-badge status-${pkg.status}`}>
                    {STATUS_LABELS[pkg.status]}
                  </span>
                </div>

                <div className="row-action-cell">
                  <button
                    className={`btn-row-action${pkg.isPinned ? " btn-row-action-pinned" : ""}`}
                    disabled={isBusy}
                    title={
                      pkg.isPinned
                        ? `Odepnout ${pkg.name}`
                        : `Připnout (ignorovat) ${pkg.name}`
                    }
                    onClick={() => void handleTogglePin(pkg)}
                  >
                    {pinningId === pkg.id ? (
                      <Loader2 size={14} className="spin" />
                    ) : pkg.isPinned ? (
                      <PinOff size={14} />
                    ) : (
                      <Pin size={14} />
                    )}
                  </button>
                  <button
                    className="btn-row-action"
                    disabled={isBusy}
                    title={`Aktualizovat ${pkg.name}`}
                    onClick={() => handleUpgradeSingle(pkg)}
                  >
                    <Download size={14} />
                  </button>
                </div>
              </div>
            ))
          )}
        </div>
      </main>

      {contextMenu && (
        <div
          className="context-menu"
          style={{ top: contextMenu.y, left: contextMenu.x }}
          onClick={(e) => e.stopPropagation()}
        >
          <button
            className="context-menu-item"
            disabled={isBusy}
            onClick={() => {
              const target = contextMenu.pkg;
              setContextMenu(null);
              handleUpgradeSingle(target);
            }}
          >
            <Download size={14} /> Aktualizovat tento balíček
          </button>
          <button
            className="context-menu-item"
            disabled={isBusy}
            onClick={() => {
              const target = contextMenu.pkg;
              setContextMenu(null);
              void handleTogglePin(target);
            }}
          >
            {contextMenu.pkg.isPinned ? (
              <>
                <PinOff size={14} /> Odepnout balíček
              </>
            ) : (
              <>
                <Pin size={14} /> Připnout (ignorovat) balíček
              </>
            )}
          </button>
          <button
            className="context-menu-item"
            onClick={() => {
              copyText(contextMenu.pkg.id, "ID balíčku");
              setContextMenu(null);
            }}
          >
            <Copy size={14} /> Kopírovat ID balíčku
          </button>
          <button
            className="context-menu-item"
            onClick={() => {
              copyText(contextMenu.pkg.name, "Název balíčku");
              setContextMenu(null);
            }}
          >
            <Copy size={14} /> Kopírovat název balíčku
          </button>
        </div>
      )}

      {historyOpen && (
        <div
          className="modal-backdrop"
          onClick={() => setHistoryOpen(false)}
          role="dialog"
          aria-modal="true"
          aria-label="Historie aktualizací"
        >
          <div
            className="modal-dialog card"
            onClick={(e) => e.stopPropagation()}
          >
            <div className="modal-header">
              <div className="modal-title-group">
                <History size={18} />
                <h2>Historie aktualizací</h2>
                <span className="count-pill">
                  {filteredHistoryEntries.length} / {historyEntries.length}
                </span>
              </div>

              <div className="modal-header-actions">
                <button
                  className="btn btn-secondary"
                  disabled={historyLoading}
                  onClick={() => void loadHistory()}
                >
                  <RefreshCw size={14} className={historyLoading ? "spin" : ""} />
                  Obnovit
                </button>
                <button
                  className="btn btn-secondary"
                  onClick={() => void handleOpenAuditLogFile()}
                >
                  <ExternalLink size={14} />
                  Otevřít soubor logu
                </button>
                <button
                  className="btn btn-icon"
                  title="Zavřít"
                  onClick={() => setHistoryOpen(false)}
                >
                  <X size={16} />
                </button>
              </div>
            </div>

            <div className="modal-toolbar">
              <div className="search-box modal-search-box">
                <Search size={15} />
                <input
                  type="text"
                  placeholder="Filtrovat podle balíčku, ID, varianty nebo chyby…"
                  value={historySearch}
                  onChange={(e) => setHistorySearch(e.target.value)}
                />
              </div>

              <div className="history-filter-pills">
                {(
                  [
                    ["all", "Vše"],
                    ["succeeded", "Úspěšné"],
                    ["failed", "Neúspěšné"],
                    ["cancelled", "Zrušené"],
                  ] as [HistoryStatusFilter, string][]
                ).map(([value, label]) => (
                  <button
                    key={value}
                    className={`filter-pill${
                      historyStatusFilter === value ? " filter-pill-active" : ""
                    }`}
                    onClick={() => setHistoryStatusFilter(value)}
                  >
                    {label}
                  </button>
                ))}
              </div>
            </div>

            {historyError && (
              <div className="modal-error">
                <strong>Chyba při načítání historie:</strong> {historyError}
              </div>
            )}

            <div className="history-table-head">
              <span>Čas</span>
              <span>Akce</span>
              <span>Balíček</span>
              <span>Verze</span>
              <span>Varianta</span>
              <span className="align-right">Stav</span>
              <span className="align-right">Trvání</span>
            </div>

            <div className="history-table-body">
              {historyLoading && historyEntries.length === 0 ? (
                <div className="empty-state">
                  <Loader2 size={32} className="spin" />
                  <p>Načítám historii aktualizací…</p>
                </div>
              ) : filteredHistoryEntries.length === 0 ? (
                <div className="empty-state">
                  <History size={38} />
                  <h2>
                    {historyEntries.length === 0
                      ? "Historie je zatím prázdná"
                      : "Žádné záznamy neodpovídají filtru"}
                  </h2>
                  <p>
                    {historyEntries.length === 0
                      ? "Jakmile provedete aktualizaci nebo připnutí balíčku, záznam se uloží do audit-log.jsonl."
                      : "Zkuste upravit hledaný text nebo vybraný filtr stavu."}
                  </p>
                </div>
              ) : (
                filteredHistoryEntries.map((entry, idx) => (
                  <div
                    className="history-row"
                    key={`${entry.timestamp}-${entry.packageId}-${idx}`}
                    title={entry.errorMessage ?? undefined}
                  >
                    <span className="history-ts">
                      {formatLocalTimestamp(entry.timestamp)}
                    </span>

                    <span>
                      <span className={`action-badge action-${entry.action}`}>
                        {AUDIT_ACTION_LABELS[entry.action] ?? entry.action}
                      </span>
                    </span>

                    <div className="pkg-info">
                      <div className="pkg-name" title={entry.packageName}>
                        {entry.packageName}
                      </div>
                      <div className="pkg-id" title={entry.packageId}>
                        {entry.packageId}
                      </div>
                      {entry.errorMessage && (
                        <div
                          className="history-error-note"
                          title={entry.errorMessage}
                        >
                          {entry.errorMessage}
                        </div>
                      )}
                    </div>

                    <div className="pkg-versions">
                      {entry.fromVersion || entry.toVersion ? (
                        <>
                          <span className="ver-old">
                            {entry.fromVersion ?? "?"}
                          </span>
                          <span className="ver-arrow">→</span>
                          <span className="ver-new">
                            {entry.toVersion ?? "?"}
                          </span>
                        </>
                      ) : (
                        <span className="ver-old">—</span>
                      )}
                    </div>

                    <span>
                      <span className={`variant-pill variant-${entry.variant}`}>
                        {entry.variant}
                      </span>
                    </span>

                    <div
                      className="status-cell"
                      title={
                        entry.errorMessage
                          ? `${entry.errorMessage} (kód ${entry.exitCode})`
                          : `Kód ${entry.exitCode}`
                      }
                    >
                      <span className={`status-badge status-${entry.status}`}>
                        {AUDIT_STATUS_LABELS[entry.status] ?? entry.status}
                      </span>
                    </div>

                    <span className="history-duration align-right">
                      {formatDuration(entry.durationMs)}
                    </span>
                  </div>
                ))
              )}
            </div>

            <div className="modal-footer">
              <span className="subtitle">
                Sdílený audit log (<code>audit-log.jsonl</code>) pro WPF-UI i
                Tauri v2
              </span>
              <button
                className="btn btn-secondary"
                onClick={() => setHistoryOpen(false)}
              >
                Zavřít
              </button>
            </div>
          </div>
        </div>
      )}

      <footer className="card log-card">
        <div
          className="log-header"
          onClick={() => setLogExpanded((v) => !v)}
          role="button"
          tabIndex={0}
        >
          <div className="log-title">
            {logExpanded ? <ChevronDown size={16} /> : <ChevronRight size={16} />}
            <Terminal size={15} />
            <strong>Živý výstup (winget log)</strong>
            <span className="log-status">{statusMessage}</span>
          </div>

          <div
            className="log-actions"
            onClick={(e) => e.stopPropagation()}
          >
            <button
              className="btn-link"
              onClick={() => copyText(logs.join("\n"), "Log")}
            >
              <Copy size={13} /> Kopírovat
            </button>
            <button className="btn-link" onClick={() => setLogs([])}>
              <Trash2 size={13} /> Vymazat
            </button>
          </div>
        </div>

        {logExpanded && (
          <pre className="log-output" ref={logRef}>
            {logs.length > 0 ? logs.join("\n") : "Zatím žádný výstup…"}
          </pre>
        )}
      </footer>
    </div>
  );
}
