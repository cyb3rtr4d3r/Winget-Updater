use regex::Regex;
use serde::{Deserialize, Serialize};
use std::sync::OnceLock;

#[derive(Debug, Clone, Serialize, Deserialize, PartialEq, Eq)]
#[serde(rename_all = "camelCase")]
pub struct WingetPackage {
    pub name: String,
    pub id: String,
    pub current_version: String,
    pub available_version: String,
    pub source: String,
    #[serde(default)]
    pub is_pinned: bool,
    #[serde(default)]
    pub pin_type: Option<String>,
}

#[derive(Debug, Clone, Serialize, Deserialize, PartialEq, Eq)]
#[serde(rename_all = "camelCase")]
pub struct WingetPin {
    pub name: String,
    pub id: String,
    pub version: String,
    pub source: String,
    pub pin_type: String,
    pub pinned_version: Option<String>,
}

fn ansi_regex() -> &'static Regex {
    static RE: OnceLock<Regex> = OnceLock::new();
    RE.get_or_init(|| Regex::new(r"\x1B\[[0-9;?]*[ -/]*[@-~]").unwrap())
}

fn header_col_regex() -> &'static Regex {
    static RE: OnceLock<Regex> = OnceLock::new();
    RE.get_or_init(|| Regex::new(r"\S+(?: \S+)*").unwrap())
}

fn separator_regex() -> &'static Regex {
    static RE: OnceLock<Regex> = OnceLock::new();
    RE.get_or_init(|| Regex::new(r"^-{20,}$").unwrap())
}

fn spinner_only_regex() -> &'static Regex {
    static RE: OnceLock<Regex> = OnceLock::new();
    RE.get_or_init(|| Regex::new(r"^[\s\\|/\-█▓▒░]+$").unwrap())
}

pub fn sanitize_line(raw: &str) -> String {
    if raw.is_empty() {
        return String::new();
    }

    let cleaned = ansi_regex().replace_all(raw, "");
    let visual = if cleaned.contains('\r') {
        cleaned
            .split('\r')
            .rev()
            .find(|seg| !seg.trim().is_empty())
            .unwrap_or("")
    } else {
        cleaned.as_ref()
    };

    visual.trim_end().to_string()
}

pub fn is_noisy_progress_line(line: &str) -> bool {
    let trimmed = line.trim();
    if trimmed.is_empty() || spinner_only_regex().is_match(trimmed) {
        return true;
    }

    trimmed.contains('█') && (trimmed.contains('░') || trimmed.contains('▒'))
}

fn safe_slice_chars(line: &str, start_char: usize, end_char: usize) -> String {
    let chars: Vec<char> = line.chars().collect();
    if start_char >= chars.len() {
        return String::new();
    }
    let clamped_end = end_char.min(chars.len());
    if clamped_end <= start_char {
        return String::new();
    }
    chars[start_char..clamped_end]
        .iter()
        .collect::<String>()
        .trim()
        .to_string()
}

pub fn parse_upgrade_list(raw_output: &str) -> Vec<WingetPackage> {
    let mut results = Vec::new();
    if raw_output.trim().is_empty() {
        return results;
    }

    let lines: Vec<String> = raw_output.split('\n').map(sanitize_line).collect();

    let sep_idx = match (1..lines.len()).find(|&i| separator_regex().is_match(lines[i].trim())) {
        Some(idx) => idx,
        None => return results,
    };

    let header_line = &lines[sep_idx - 1];
    // Convert byte offsets from Regex into character indices for safe UTF-8 slicing (e.g. Czech "Název").
    let col_starts: Vec<usize> = header_col_regex()
        .find_iter(header_line)
        .map(|m| header_line[..m.start()].chars().count())
        .collect();

    if col_starts.len() < 4 {
        return results;
    }

    let name_start = col_starts[0];
    let id_start = col_starts[1];
    let version_start = col_starts[2];
    let available_start = col_starts[3];
    let source_start = col_starts.get(4).copied();

    for line in &lines[sep_idx + 1..] {
        if line.trim().is_empty() {
            if !results.is_empty() {
                break;
            }
            continue;
        }

        if separator_regex().is_match(line.trim()) {
            break;
        }

        let char_len = line.chars().count();
        if char_len <= available_start {
            if !results.is_empty() {
                break;
            }
            continue;
        }

        let name = safe_slice_chars(line, name_start, id_start);
        let id = safe_slice_chars(line, id_start, version_start);
        let current_version = safe_slice_chars(line, version_start, available_start);
        let available_version = match source_start {
            Some(s) => safe_slice_chars(line, available_start, s),
            None => safe_slice_chars(line, available_start, char_len),
        };
        let source = match source_start {
            Some(s) => safe_slice_chars(line, s, char_len),
            None => String::new(),
        };

        if name.is_empty() || id.is_empty() || id.contains(' ') || available_version.is_empty() {
            if !results.is_empty() {
                break;
            }
            continue;
        }

        results.push(WingetPackage {
            name,
            id,
            current_version,
            available_version,
            source,
            is_pinned: false,
            pin_type: None,
        });
    }

    results
}

pub fn parse_pin_list(raw_output: &str) -> Vec<WingetPin> {
    let mut results = Vec::new();
    if raw_output.trim().is_empty() {
        return results;
    }

    let lines: Vec<String> = raw_output.split('\n').map(sanitize_line).collect();

    let sep_idx = match (1..lines.len()).find(|&i| separator_regex().is_match(lines[i].trim())) {
        Some(idx) => idx,
        None => return results,
    };

    let header_line = &lines[sep_idx - 1];
    let col_starts: Vec<usize> = header_col_regex()
        .find_iter(header_line)
        .map(|m| header_line[..m.start()].chars().count())
        .collect();

    if col_starts.len() < 4 {
        return results;
    }

    let name_start = col_starts[0];
    let id_start = col_starts[1];
    let version_start = col_starts[2];
    let source_start = col_starts[3];
    let pin_type_start = col_starts.get(4).copied();
    let pinned_version_start = col_starts.get(5).copied();

    for line in &lines[sep_idx + 1..] {
        if line.trim().is_empty() {
            if !results.is_empty() {
                break;
            }
            continue;
        }

        if separator_regex().is_match(line.trim()) {
            break;
        }

        let char_len = line.chars().count();
        if char_len <= source_start {
            if !results.is_empty() {
                break;
            }
            continue;
        }

        let name = safe_slice_chars(line, name_start, id_start);
        let id = safe_slice_chars(line, id_start, version_start);
        let version = safe_slice_chars(line, version_start, source_start);
        let source = match pin_type_start {
            Some(pt) => safe_slice_chars(line, source_start, pt),
            None => safe_slice_chars(line, source_start, char_len),
        };
        let pin_type = match (pin_type_start, pinned_version_start) {
            (Some(pt), Some(pv)) => safe_slice_chars(line, pt, pv),
            (Some(pt), None) => safe_slice_chars(line, pt, char_len),
            (None, _) => "Pinning".to_string(),
        };
        let pinned_version = pinned_version_start
            .map(|pv| safe_slice_chars(line, pv, char_len))
            .filter(|v| !v.is_empty());

        if name.is_empty() || id.is_empty() || id.contains(' ') {
            if !results.is_empty() {
                break;
            }
            continue;
        }

        results.push(WingetPin {
            name,
            id,
            version,
            source,
            pin_type: if pin_type.is_empty() {
                "Pinning".to_string()
            } else {
                pin_type
            },
            pinned_version,
        });
    }

    results
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn parses_english_real_output() {
        let sample = "\
Name                                                               Id                                Version         Available       Source
-------------------------------------------------------------------------------------------------------------------------------------------
7-Zip 25.01 (x64)                                                  7zip.7zip                         25.01           26.06           winget
Python Launcher                                                    Python.Launcher                   < 3.14.7        3.15.3          winget
Zoom                                                               Zoom.Zoom.EXE                     5.9.3 (3169)    7.2.5 (51704)   winget
3 upgrades available.";

        let pkgs = parse_upgrade_list(sample);
        assert_eq!(pkgs.len(), 3);
        assert_eq!(pkgs[0].id, "7zip.7zip");
        assert_eq!(pkgs[1].current_version, "< 3.14.7");
        assert_eq!(pkgs[2].available_version, "7.2.5 (51704)");
    }

    #[test]
    fn parses_czech_headers_with_diacritics() {
        let sample = "\
Název                    ID                  Verze       K dispozici   Zdroj
-----------------------------------------------------------------------------
VLC media player         VideoLAN.VLC        3.0.23      3.0.24        winget
1 dostupná aktualizace.";

        let pkgs = parse_upgrade_list(sample);
        assert_eq!(pkgs.len(), 1);
        assert_eq!(pkgs[0].name, "VLC media player");
        assert_eq!(pkgs[0].id, "VideoLAN.VLC");
        assert_eq!(pkgs[0].available_version, "3.0.24");
    }

    #[test]
    fn parses_english_pin_list() {
        let sample = "\
Name               Id                  Version   Source   Pin type   Pinned version
-----------------------------------------------------------------------------------
7-Zip 25.01 (x64)  7zip.7zip           25.01     winget   Pinning
Python 3.12        Python.Python.3.12  3.12.4    winget   Gating     3.12.*
VLC media player   VideoLAN.VLC        3.0.23    winget   Blocking
";

        let pins = parse_pin_list(sample);
        assert_eq!(pins.len(), 3);
        assert_eq!(pins[0].id, "7zip.7zip");
        assert_eq!(pins[0].pin_type, "Pinning");
        assert_eq!(pins[0].pinned_version, None);
        assert_eq!(pins[1].id, "Python.Python.3.12");
        assert_eq!(pins[1].pin_type, "Gating");
        assert_eq!(pins[1].pinned_version.as_deref(), Some("3.12.*"));
        assert_eq!(pins[2].pin_type, "Blocking");
    }

    #[test]
    fn parses_czech_pin_list_with_diacritics() {
        let sample = "\
Název              ID                Verze    Zdroj    Typ připnutí  Připnutá verze
-----------------------------------------------------------------------------------
VLC media player   VideoLAN.VLC      3.0.23   winget   Připnutí
";

        let pins = parse_pin_list(sample);
        assert_eq!(pins.len(), 1);
        assert_eq!(pins[0].name, "VLC media player");
        assert_eq!(pins[0].id, "VideoLAN.VLC");
        assert_eq!(pins[0].pin_type, "Připnutí");
        assert_eq!(pins[0].pinned_version, None);
    }

    #[test]
    fn parses_empty_pin_list() {
        let sample = "There are no pins configured.\n";
        assert!(parse_pin_list(sample).is_empty());
    }
}
