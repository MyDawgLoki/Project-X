//! Wave 9: tab preservation decisions. OneTab restore and capacity, session and workspace recovery,
//! second-launch requests and the Home command's resume check. C# only creates windows and tabs.
use crate::{flag, out_string, text};
use std::ffi::c_char;

/// Most OneTab groups a profile keeps. Locked groups are never evicted.
pub const ONETAB_LIMIT: usize = 200;

/// Restore all: every entry with a valid address opens as a lazy tab, in order. Duplicates are separate entries.
pub fn restore_plan(valid: &[bool]) -> Vec<bool> {
    valid.to_vec()
}

/// Entries that stay after a restore. A locked group keeps everything. An unlocked group drops only the entries
/// whose tab was actually created and is deleted only when nothing is left.
pub fn after_restore(created: &[bool], locked: bool) -> (Vec<bool>, bool) {
    if locked {
        return (vec![true; created.len()], false);
    }
    let keep: Vec<bool> = created.iter().map(|c| !c).collect();
    let empty = !keep.iter().any(|k| *k);
    (keep, empty)
}

/// Capacity check before a collapse adds one group at the front. groups_locked lists the existing groups,
/// newest first. Returns the groups to evict (oldest unlocked first), or None when the collapse must be refused
/// because not enough unlocked groups exist. Nothing is changed by the caller until this says yes.
pub fn collapse_plan(groups_locked: &[bool], limit: usize) -> Option<Vec<bool>> {
    let limit = limit.max(1);
    let needed = (groups_locked.len() + 1).saturating_sub(limit);
    let mut evict = vec![false; groups_locked.len()];
    let mut left = needed;
    for i in (0..groups_locked.len()).rev() {
        if left == 0 {
            break;
        }
        if !groups_locked[i] {
            evict[i] = true;
            left -= 1;
        }
    }
    (left == 0).then_some(evict)
}

pub const TAB_VALID: u8 = 1;
pub const TAB_GROUP_OK: u8 = 2;
pub const TAB_ACTIVE: u8 = 4;
pub const KEEP_TAB: u8 = 1;
pub const KEEP_GROUP: u8 = 2;
pub const KEEP_ACTIVE: u8 = 4;

/// Recovery and workspace snapshot validation. No tab limit: every valid tab is kept, in order.
/// window_ok says whether a window's container still exists, counts how many tabs each window has and
/// flags carries TAB_* bits per tab. Returns KEEP_* bits per tab and whether each window is kept.
/// A window survives when its container exists and it has at least one valid tab. At most one tab per kept
/// window stays active: the first valid active one.
pub fn recovery_plan(window_ok: &[bool], counts: &[usize], flags: &[u8]) -> (Vec<u8>, Vec<bool>) {
    let mut keep = vec![0u8; flags.len()];
    let mut windows = vec![false; window_ok.len()];
    let mut start = 0usize;
    for (w, (&ok, &count)) in window_ok.iter().zip(counts).enumerate() {
        let end = (start + count).min(flags.len());
        if ok {
            let mut active = false;
            for i in start..end {
                let f = flags[i];
                if f & TAB_VALID == 0 {
                    continue;
                }
                let mut k = KEEP_TAB;
                if f & TAB_GROUP_OK != 0 {
                    k |= KEEP_GROUP;
                }
                if f & TAB_ACTIVE != 0 && !active {
                    k |= KEEP_ACTIVE;
                    active = true;
                }
                keep[i] = k;
                windows[w] = true;
            }
        }
        start = end;
    }
    (keep, windows)
}

/// How many restored tabs a window adds before yielding to the message loop. Restored tabs are lazy
/// (no web view until selected), so batches only keep the interface responsive with very large snapshots.
pub const RESTORE_BATCH: usize = 25;

// ----- Second launch -----

pub const LAUNCH_MAGIC: &str = "PX-LAUNCH/1";

/// A second launch hands its request to the running window as versioned text: the header, a flags line and
/// the address line (empty for a plain focus request).
pub fn launch_encode(url: &str, private: bool) -> Option<String> {
    if url.contains(['\r', '\n', '\0']) || url.len() > 4096 {
        return None;
    }
    Some(format!(
        "{LAUNCH_MAGIC}\nprivate={}\n{url}",
        u8::from(private)
    ))
}

/// Decoded request: (private, address text). Plain text without the header is a request from an older copy
/// of Project-X and never asks for private mode. An unknown version or malformed header is refused (None).
pub fn launch_decode(data: &str) -> Option<(bool, String)> {
    if !data.starts_with("PX-LAUNCH/") {
        if data.contains(['\r', '\n']) {
            return None;
        }
        return Some((false, data.to_string()));
    }
    let mut lines = data.split('\n');
    if lines.next()? != LAUNCH_MAGIC {
        return None;
    }
    let private = match lines.next()? {
        "private=0" => false,
        "private=1" => true,
        _ => return None,
    };
    let url = lines.next().unwrap_or("");
    if lines.next().is_some() || url.contains('\r') {
        return None;
    }
    Some((private, url.to_string()))
}

pub const LAUNCH_IGNORE: i32 = 0;
pub const LAUNCH_FOCUS: i32 = 1;
pub const LAUNCH_REGULAR_TAB: i32 = 2;
pub const LAUNCH_PRIVATE_WINDOW: i32 = 3;
pub const LAUNCH_REFUSE_PRIVATE: i32 = 4;
pub const LAUNCH_DEFER: i32 = 5;

/// What the running window does with a forwarded request. A private request never becomes a regular tab:
/// it opens a private window or is refused with a message.
pub fn launch_action(private: bool, has_url: bool, locked: bool, ready: bool) -> i32 {
    if locked {
        return if private {
            LAUNCH_REFUSE_PRIVATE
        } else {
            LAUNCH_IGNORE
        };
    }
    if private {
        return if ready {
            LAUNCH_PRIVATE_WINDOW
        } else {
            LAUNCH_REFUSE_PRIVATE
        };
    }
    if !has_url {
        return LAUNCH_FOCUS;
    }
    if ready {
        LAUNCH_REGULAR_TAB
    } else {
        LAUNCH_DEFER
    }
}

// ----- Home command -----

pub const HOME_ABORT: i32 = 0;
pub const HOME_REPLACE: i32 = 1;
pub const HOME_REPLACE_AND_SHOW: i32 = 2;

/// After awaiting site cleanup the tab may be gone, the browser may be locked or another tab may be selected.
pub fn home_resume(exists: bool, selected: bool, locked: bool) -> i32 {
    if locked || !exists {
        HOME_ABORT
    } else if selected {
        HOME_REPLACE_AND_SHOW
    } else {
        HOME_REPLACE
    }
}

// ----- FFI -----

unsafe fn bools(list: *const u8, count: usize) -> Vec<bool> {
    if list.is_null() || count == 0 {
        return Vec::new();
    }
    std::slice::from_raw_parts(list, count)
        .iter()
        .map(|b| *b != 0)
        .collect()
}

unsafe fn write_bools(out: *mut u8, values: &[bool]) {
    if out.is_null() {
        return;
    }
    for (i, v) in values.iter().enumerate() {
        *out.add(i) = u8::from(*v);
    }
}

/// Writes 1 for each entry Restore all opens. Returns how many open.
///
/// # Safety
/// Valid and out must each point to count bytes (or be null when count is 0).
#[no_mangle]
pub unsafe extern "C" fn px_onetab_restore(valid: *const u8, count: usize, out: *mut u8) -> i32 {
    let plan = restore_plan(&bools(valid, count));
    write_bools(out, &plan);
    plan.iter().filter(|p| **p).count() as i32
}

/// Writes 1 for each entry that stays in the group. Returns 1 when the group should be deleted.
///
/// # Safety
/// Created and out must each point to count bytes (or be null when count is 0).
#[no_mangle]
pub unsafe extern "C" fn px_onetab_keep(
    created: *const u8,
    count: usize,
    locked: i32,
    out: *mut u8,
) -> i32 {
    let (keep, delete) = after_restore(&bools(created, count), locked != 0);
    write_bools(out, &keep);
    flag(delete)
}

/// Writes 1 for each existing group to evict before adding a new one. Returns the eviction count, or -1 when
/// the collection is full of locked groups and the collapse must be refused.
///
/// # Safety
/// Locked and out must each point to count bytes (or be null when count is 0).
#[no_mangle]
pub unsafe extern "C" fn px_onetab_collapse(
    locked: *const u8,
    count: usize,
    limit: usize,
    out: *mut u8,
) -> i32 {
    match collapse_plan(&bools(locked, count), limit) {
        Some(evict) => {
            write_bools(out, &evict);
            evict.iter().filter(|e| **e).count() as i32
        }
        None => -1,
    }
}

#[no_mangle]
pub extern "C" fn px_onetab_limit() -> usize {
    ONETAB_LIMIT
}

/// Recovery plan. Writes KEEP_* bits for each tab into out_tabs and 1/0 for each window into out_windows.
/// Returns how many windows are kept.
///
/// # Safety
/// window_ok and out_windows point to windows bytes, counts to windows u32 values, flags and out_tabs to tabs bytes.
#[no_mangle]
pub unsafe extern "C" fn px_recovery_plan(
    window_ok: *const u8,
    counts: *const u32,
    windows: usize,
    flags: *const u8,
    tabs: usize,
    out_tabs: *mut u8,
    out_windows: *mut u8,
) -> i32 {
    let ok = bools(window_ok, windows);
    let counts: Vec<usize> = if counts.is_null() || windows == 0 {
        Vec::new()
    } else {
        std::slice::from_raw_parts(counts, windows)
            .iter()
            .map(|c| *c as usize)
            .collect()
    };
    let flags: &[u8] = if flags.is_null() || tabs == 0 {
        &[]
    } else {
        std::slice::from_raw_parts(flags, tabs)
    };
    let (keep, kept) = recovery_plan(&ok, &counts, flags);
    if !out_tabs.is_null() {
        std::ptr::copy_nonoverlapping(keep.as_ptr(), out_tabs, keep.len());
    }
    write_bools(out_windows, &kept);
    kept.iter().filter(|k| **k).count() as i32
}

#[no_mangle]
pub extern "C" fn px_restore_batch() -> usize {
    RESTORE_BATCH
}

/// The versioned request text, or NULL when the address cannot be carried.
///
/// # Safety
/// Url must be null or null-terminated UTF-8. Free the result with px_string_free.
#[no_mangle]
pub unsafe extern "C" fn px_launch_encode(url: *const c_char, private: i32) -> *mut c_char {
    out_string(launch_encode(text(url), private != 0))
}

/// The address text of a forwarded request, or NULL when the request is refused. Private is written as 1/0.
///
/// # Safety
/// Data must be null-terminated UTF-8 and private valid for one write. Free the result with px_string_free.
#[no_mangle]
pub unsafe extern "C" fn px_launch_decode(data: *const c_char, private: *mut i32) -> *mut c_char {
    match launch_decode(text(data)) {
        Some((p, url)) => {
            if !private.is_null() {
                *private = flag(p);
            }
            out_string(Some(url))
        }
        None => std::ptr::null_mut(),
    }
}

#[no_mangle]
pub extern "C" fn px_launch_action(private: i32, has_url: i32, locked: i32, ready: i32) -> i32 {
    launch_action(private != 0, has_url != 0, locked != 0, ready != 0)
}

#[no_mangle]
pub extern "C" fn px_home_resume(exists: i32, selected: i32, locked: i32) -> i32 {
    home_resume(exists != 0, selected != 0, locked != 0)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn group(n: usize, dup_every: usize) -> Vec<String> {
        (0..n)
            .map(|i| {
                format!(
                    "https://onetab.test/{}",
                    if dup_every > 0 && i % dup_every == 0 {
                        0
                    } else {
                        i
                    }
                )
            })
            .collect()
    }

    #[test]
    fn restore_keeps_every_entry_until_created() {
        for n in [59usize, 60, 61, 125] {
            let urls = group(n, 7);
            let valid: Vec<bool> = urls.iter().map(|_| true).collect();
            let plan = restore_plan(&valid);
            assert_eq!(
                plan.iter().filter(|p| **p).count(),
                n,
                "all {n} open, duplicates included"
            );
            // Unlocked: everything created, group deleted.
            let (keep, delete) = after_restore(&plan, false);
            assert!(delete && keep.iter().all(|k| !k));
            // Locked: nothing removed.
            let (keep, delete) = after_restore(&plan, true);
            assert!(!delete && keep.len() == n && keep.iter().all(|k| *k));
            // A tab that failed to open stays saved, counted by entry identity, not by address.
            let mut created = plan.clone();
            created[n - 1] = false;
            created[0] = false;
            let (keep, delete) = after_restore(&created, false);
            assert!(!delete);
            assert_eq!(keep.iter().filter(|k| **k).count(), 2);
            assert!(keep[0] && keep[n - 1]);
        }
    }

    #[test]
    fn invalid_entries_are_not_opened_and_stay() {
        let valid = [true, false, true];
        let plan = restore_plan(&valid);
        assert_eq!(plan, vec![true, false, true]);
        let (keep, delete) = after_restore(&plan, false);
        assert_eq!(keep, vec![false, true, false]);
        assert!(!delete);
        assert_eq!(after_restore(&[], false), (vec![], true));
    }

    #[test]
    fn collapse_capacity_decided_before_mutation() {
        assert_eq!(
            collapse_plan(&[true; 199], ONETAB_LIMIT),
            Some(vec![false; 199])
        );
        assert_eq!(collapse_plan(&[true; 200], ONETAB_LIMIT), None);
        let mut mixed = vec![true; 200];
        mixed[150] = true;
        mixed[10] = false;
        mixed[120] = false;
        let evict = collapse_plan(&mixed, ONETAB_LIMIT).unwrap();
        assert_eq!(evict.iter().filter(|e| **e).count(), 1);
        assert!(evict[120], "oldest unlocked goes first");
        // Over the limit already (older data): evict enough unlocked groups or refuse.
        let mut over = vec![false; 203];
        over[0] = true;
        assert_eq!(
            collapse_plan(&over, ONETAB_LIMIT)
                .unwrap()
                .iter()
                .filter(|e| **e)
                .count(),
            4
        );
        let mut stuck = vec![true; 203];
        stuck[5] = false;
        assert_eq!(collapse_plan(&stuck, ONETAB_LIMIT), None);
        assert_eq!(collapse_plan(&[], ONETAB_LIMIT), Some(vec![]));
    }

    #[test]
    fn ffi_collapse_and_restore() {
        let locked = [1u8; 200];
        let mut out = vec![9u8; 200];
        assert_eq!(
            unsafe { px_onetab_collapse(locked.as_ptr(), 200, ONETAB_LIMIT, out.as_mut_ptr()) },
            -1
        );
        assert!(out.iter().all(|o| *o == 9), "refusal writes nothing");
        let valid = [1u8; 61];
        let mut plan = vec![0u8; 61];
        assert_eq!(
            unsafe { px_onetab_restore(valid.as_ptr(), 61, plan.as_mut_ptr()) },
            61
        );
        let mut keep = vec![9u8; 61];
        assert_eq!(
            unsafe { px_onetab_keep(plan.as_ptr(), 61, 0, keep.as_mut_ptr()) },
            1
        );
        assert!(keep.iter().all(|k| *k == 0));
    }

    #[test]
    fn recovery_has_no_tab_limit() {
        // 41 tabs across two windows, active tab last, one invalid tab, one window with a removed container.
        let counts = [30usize, 11, 5];
        let ok = [true, true, false];
        let mut flags = vec![TAB_VALID | TAB_GROUP_OK; 46];
        flags[40] |= TAB_ACTIVE;
        flags[3] = 0;
        flags[7] = TAB_VALID;
        let (keep, windows) = recovery_plan(&ok, &counts, &flags);
        assert_eq!(windows, vec![true, true, false]);
        assert_eq!(
            keep[..41].iter().filter(|k| **k & KEEP_TAB != 0).count(),
            40
        );
        assert_eq!(keep[3], 0);
        assert_eq!(
            keep[7], KEEP_TAB,
            "an over-long group is cleared, the tab kept"
        );
        assert!(
            keep[40] & KEEP_ACTIVE != 0,
            "active tab past entry 40 survives"
        );
        assert!(keep[41..].iter().all(|k| *k == 0));
        let big = vec![TAB_VALID; 500];
        let (keep, windows) = recovery_plan(&[true], &[500], &big);
        assert!(windows[0] && keep.iter().all(|k| *k == KEEP_TAB));
        // Two active flags: only the first stays active.
        let (keep, _) = recovery_plan(
            &[true],
            &[3],
            &[TAB_VALID | TAB_ACTIVE, TAB_VALID, TAB_VALID | TAB_ACTIVE],
        );
        assert_eq!(keep, vec![KEEP_TAB | KEEP_ACTIVE, KEEP_TAB, KEEP_TAB]);
        // Counts longer than the flag list are clamped.
        let (keep, windows) = recovery_plan(&[true, true], &[2, 9], &[TAB_VALID, 0, TAB_VALID]);
        assert_eq!(
            (keep, windows),
            (vec![KEEP_TAB, 0, KEEP_TAB], vec![true, true])
        );
    }

    #[test]
    fn launch_requests_carry_private_mode() {
        let req = launch_encode("https://example.org/a?b=1", true).unwrap();
        assert_eq!(
            launch_decode(&req),
            Some((true, "https://example.org/a?b=1".into()))
        );
        assert_eq!(
            launch_decode(&launch_encode("", false).unwrap()),
            Some((false, String::new()))
        );
        assert_eq!(
            launch_decode(&launch_encode("", true).unwrap()),
            Some((true, String::new()))
        );
        // Requests from an older copy are plain addresses and never private.
        assert_eq!(
            launch_decode("https://example.org/"),
            Some((false, "https://example.org/".into()))
        );
        assert_eq!(launch_decode(""), Some((false, String::new())));
        // Unknown versions, bad flags and smuggled lines are refused.
        assert_eq!(
            launch_decode("PX-LAUNCH/2\nprivate=1\nhttps://a.test/"),
            None
        );
        assert_eq!(
            launch_decode("PX-LAUNCH/1\nprivate=yes\nhttps://a.test/"),
            None
        );
        assert_eq!(
            launch_decode("PX-LAUNCH/1\nprivate=0\nhttps://a.test/\nextra"),
            None
        );
        assert_eq!(launch_decode("PX-LAUNCH/1"), None);
        assert_eq!(launch_decode("https://a.test/\nhttps://b.test/"), None);
        assert_eq!(launch_encode("https://a.test/\nx", false), None);
    }

    #[test]
    fn private_requests_never_become_regular_tabs() {
        assert_eq!(
            launch_action(true, true, false, true),
            LAUNCH_PRIVATE_WINDOW
        );
        assert_eq!(
            launch_action(true, false, false, true),
            LAUNCH_PRIVATE_WINDOW
        );
        assert_eq!(launch_action(true, true, true, true), LAUNCH_REFUSE_PRIVATE);
        assert_eq!(
            launch_action(true, true, false, false),
            LAUNCH_REFUSE_PRIVATE
        );
        assert_eq!(launch_action(false, true, false, true), LAUNCH_REGULAR_TAB);
        assert_eq!(launch_action(false, false, false, true), LAUNCH_FOCUS);
        assert_eq!(launch_action(false, true, false, false), LAUNCH_DEFER);
        assert_eq!(launch_action(false, true, true, true), LAUNCH_IGNORE);
    }

    #[test]
    fn home_rechecks_after_await() {
        assert_eq!(home_resume(true, true, false), HOME_REPLACE_AND_SHOW);
        assert_eq!(home_resume(true, false, false), HOME_REPLACE);
        assert_eq!(home_resume(false, true, false), HOME_ABORT);
        assert_eq!(home_resume(true, true, true), HOME_ABORT);
    }
}
