export type PackageStatus =
  | "pending"
  | "queued"
  | "running"
  | "succeeded"
  | "failed"
  | "cancelled";

export interface WingetPackage {
  name: string;
  id: string;
  currentVersion: string;
  availableVersion: string;
  source: string;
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
