import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { invoke } from "@tauri-apps/api/core";
import { listen } from "@tauri-apps/api/event";
import {
  CheckCircle2,
  ChevronDown,
  ChevronRight,
  Copy,
  Download,
  Loader2,
  Moon,
  RefreshCw,
  RotateCcw,
  Search,
  Square,
  Sun,
  Terminal,
  Trash2,
} from "lucide-react";
import type {
  PackageRow,
  PackageStatus,
  PackageUpgradeResult,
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

export default function App() {
  const [theme, setTheme] = useState<"dark" | "light">(() =>
    window.matchMedia("(prefers-color-scheme: light)").matches ? "light" : "dark"
  );
  const [packages, setPackages] = useState<PackageRow[]>([]);
  const [search, setSearch] = useState("");
  const [options, setOptions] = useState<UpgradeOptions>({
    silent: true,
    acceptPackageAgreements: true,
    includeUnknown: false,
  });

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

  const [logExpanded, setLogExpanded] = useState(false);
  const [logs, setLogs] = useState<string[]>([]);
  const logRef = useRef<HTMLPreElement | null>(null);
  const cancelRequestedRef = useRef(false);

  const appendLog = useCallback((line: string) => {
    const now = new Date();
    const ts = now.toTimeString().slice(0, 8);
    setLogs((prev) => [...prev, `[${ts}] ${line}`]);
  }, []);

  useEffect(() => {
    document.documentElement.dataset.theme = theme;
  }, [theme]);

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
            selected: true,
            status: "pending",
            statusDetail: "",
          }))
        );

        setStatusMessage(
          list.length === 0
            ? "Všechny sledované aplikace jsou aktuální."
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
    void loadUpgrades(options.includeUnknown);
  }, [loadUpgrades, options.includeUnknown]);

  const filteredPackages = useMemo(() => {
    const q = search.trim().toLowerCase();
    if (!q) return packages;
    return packages.filter(
      (p) =>
        p.name.toLowerCase().includes(q) ||
        p.id.toLowerCase().includes(q) ||
        p.source.toLowerCase().includes(q)
    );
  }, [packages, search]);

  const selectedCount = useMemo(
    () => packages.filter((p) => p.selected).length,
    [packages]
  );

  const isBusy = isLoading || isUpdating;

  const toggleSelect = (id: string) => {
    if (isBusy) return;
    setPackages((prev) =>
      prev.map((p) => (p.id === id ? { ...p, selected: !p.selected } : p))
    );
  };

  const setAllSelected = (selected: boolean) => {
    if (isBusy) return;
    setPackages((prev) => prev.map((p) => ({ ...p, selected })));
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
    void runBatch(packages.filter((p) => p.selected));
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

  const upgradeButtonText =
    packages.length === 0
      ? "Aktualizovat"
      : selectedCount === 0
        ? "Vyberte balíčky"
        : selectedCount === packages.length
          ? `Aktualizovat vše (${packages.length})`
          : `Aktualizovat vybrané (${selectedCount})`;

  return (
    <div className="app-shell">
      <header className="top-bar">
        <div className="title-group">
          <div className="brand-dot">
            <RefreshCw size={18} />
          </div>
          <div>
            <h1>Winget-Updater</h1>
            <span className="subtitle">Tauri v2 • Rust + React</span>
          </div>
          <span className="count-pill">
            {selectedCount} / {packages.length} vybráno
          </span>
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
            onClick={() => setTheme((t) => (t === "dark" ? "light" : "dark"))}
          >
            {theme === "dark" ? <Sun size={16} /> : <Moon size={16} />}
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
          <span>Balíček</span>
          <span>Verze (aktuální → nová)</span>
          <span>Zdroj</span>
          <span className="align-right">Stav</span>
        </div>

        <div className="table-body">
          {!isLoading && packages.length === 0 && !errorMessage ? (
            <div className="empty-state">
              <CheckCircle2 size={44} className="text-success" />
              <h2>Všechny aplikace jsou aktuální</h2>
              <p>Nebyla nalezena žádná dostupná aktualizace přes winget.</p>
            </div>
          ) : (
            filteredPackages.map((pkg) => (
              <div className="table-row" key={pkg.id}>
                <input
                  type="checkbox"
                  checked={pkg.selected}
                  disabled={isBusy}
                  onChange={() => toggleSelect(pkg.id)}
                />

                <div className="pkg-info">
                  <div className="pkg-name" title={pkg.name}>
                    {pkg.name}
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
              </div>
            ))
          )}
        </div>
      </main>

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
              onClick={() => void navigator.clipboard.writeText(logs.join("\n"))}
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
