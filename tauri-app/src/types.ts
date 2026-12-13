export type PackageStatus =
  | "pending"
  | "queued"
  | "running"
  | "succeeded"
  | "failed"
  | "cancelled";

export type SortColumn = "Name" | "Source" | "Status";
export type ThemePreference = "System" | "Dark" | "Light";

export interface WingetPackage {
  name: string;
  id: string;
  currentVersion: string;
  availableVersion: string;
  source: string;
  isPinned: boolean;
  pinType: string | null;
}

export interface PackageRow extends WingetPackage {
  selected: boolean;
  status: PackageStatus;
  statusDetail: string;
}

export interface UpgradeOptions {
  silent: boolean;
  acceptPackageAgreements: boolean;
  includeUnknown: boolean;
}

export interface PackageUpgradeResult {
  success: boolean;
  exitCode: number;
  errorMessage: string | null;
}

export interface AppSettings {
  useSilent: boolean;
  acceptPackageAgreements: boolean;
  includeUnknown: boolean;
  themePreference: ThemePreference;
  windowWidth: number | null;
  windowHeight: number | null;
  windowLeft: number | null;
  windowTop: number | null;
  isWindowMaximized: boolean;
  sortColumn: SortColumn;
  sortDescending: boolean;
  showPinned: boolean;
}

export type AuditAction = "upgrade" | "pin" | "unpin";
export type AuditStatus = "succeeded" | "failed" | "cancelled";
export type AuditVariant = "wpf" | "tauri";

export interface AuditLogEntry {
  timestamp: string;
  variant: AuditVariant | string;
  action: AuditAction | string;
  packageId: string;
  packageName: string;
  fromVersion: string | null;
  toVersion: string | null;
  source: string;
  status: AuditStatus | string;
  exitCode: number;
  durationMs: number;
  errorMessage: string | null;
}
