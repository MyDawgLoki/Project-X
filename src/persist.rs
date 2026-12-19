//! Wave 9: persistence decisions. Profile save retry, clear-on-exit cleanup that survives a failed or
//! locked exit, recently closed tab filtering and folder-sync revision and conflict rules.
use crate::{flag, out_string, text};
use std::ffi::c_char;

// ----- Profile saves -----

/// Delay before retrying a failed profile save: 5 s, doubling, at most 5 minutes.
pub fn save_backoff_ms(failures: u32) -> u64 {
    if failures == 0 {
        return 0;
    }
    (5_000u64 << (failures - 1).min(6)).min(300_000)
}

/// Whether the timer should save now. Regular saves run every 5 seconds; after a failure the backoff decides.
pub fn save_due(
    dirty: bool,
    locked: bool,
    failures: u32,
    now_ms: i64,
    retry_at_ms: i64,
    seconds: u64,
) -> bool {
    if !dirty || locked {
        return false;
    }
    if failures > 0 {
        now_ms >= retry_at_ms
    } else {
        seconds.is_multiple_of(5)
    }
}

// ----- Clear on exit -----

fn names(list: &str) -> Vec<&str> {
    let mut out: Vec<&str> = Vec::new();
    for n in list.split('\n') {
        if n.is_empty() || n.contains('\r') || out.contains(&n) {
            continue;
        }
        out.push(n);
    }
    out
}

/// Newline-separated container names. The main profile has the empty name and travels as the marker "\u{1}",
/// so the empty string is an empty list. Blank lines and repeats are ignored.
fn parse(list: &str) -> Vec<String> {
    if list.is_empty() {
        return Vec::new();
    }
    names(list)
        .into_iter()
        .map(|n| {
            if n == "\u{1}" {
                String::new()
            } else {
                n.to_string()
            }
        })
        .collect()
}

fn join(list: &[String]) -> String {
    list.iter()
        .map(|n| if n.is_empty() { "\u{1}" } else { n.as_str() })
        .collect::<Vec<_>>()
        .join("\n")
}

/// Containers that still need their site data cleared: pending ones that were not attempted, plus every failed
/// attempt. A locked exit attempts nothing and fails everything, so all containers stay pending.
pub fn pending_after(pending: &[String], attempted: &[String], failed: &[String]) -> Vec<String> {
    let mut out: Vec<String> = Vec::new();
    for p in pending
        .iter()
        .filter(|p| !attempted.contains(p))
        .chain(failed)
    {
        if !out.contains(p) {
            out.push(p.clone());
        }
    }
    out
}

/// Clear on exit runs only for the main regular window with the option on.
pub fn exit_cleanup_needed(clear_exit: bool, main_window: bool, private: bool) -> bool {
    clear_exit && main_window && !private
}

// ----- Recently closed tabs -----

/// Whether a recently closed tab survives a history clear. All time (or an explicit session clear) removes
/// everything; a bounded range removes only tabs closed inside it. This applies to every window of the profile.
pub fn closed_keep(when: i64, since: i64, until: i64, everything: bool) -> bool {
    !everything && (when < since || when > until)
}

// ----- Folder sync -----

pub const GUARD_OK: i32 = 0;
pub const GUARD_SELF: i32 = 1;
pub const GUARD_OTHER: i32 = 2;

/// Starting sync or importing a backup is refused while this window or another window sharing the profile syncs:
/// an import would otherwise be published by the other window as a local edit.
pub fn sync_guard(op: &str, self_syncing: bool, other_syncing: bool) -> i32 {
    if op != "sync" && op != "import" {
        return GUARD_OK;
    }
    if self_syncing {
        GUARD_SELF
    } else if other_syncing {
        GUARD_OTHER
    } else {
        GUARD_OK
    }
}

pub const STEP_IDLE: i32 = 0;
pub const STEP_CONFLICT: i32 = 1;
pub const STEP_INCOMING: i32 = 2;
pub const STEP_PUBLISH: i32 = 3;

/// One sync tick. remote: the folder copy changed since the last sync. changed: local edits since then.
pub fn sync_step(remote: bool, changed: bool, pending: bool, salt_ok: bool) -> i32 {
    if remote {
        if (changed && !pending) || !salt_ok {
            STEP_CONFLICT
        } else {
            STEP_INCOMING
        }
    } else if changed {
        STEP_PUBLISH
    } else {
        STEP_IDLE
    }
}

/// An incoming revision must be newer than the last one applied or published.
pub fn revision_ok(incoming: i64, current: i64) -> bool {
    incoming > current
}

/// The revision to publish next, or None on overflow.
pub fn next_revision(current: i64) -> Option<i64> {
    current.checked_add(1).filter(|n| *n > 0)
}

pub const WRITE_OK: i32 = 0;
pub const WRITE_REMOTE_CHANGED: i32 = 1;
pub const WRITE_CONFLICT_KEPT: i32 = 2;
pub const WRITE_BUSY: i32 = 3;

/// Outcome of a guarded sync write. pre_match: the folder copy matched the last synced digest under the lock.
/// replaced_match: the copy that the atomic replace moved aside still matched it. When another writer slipped in
/// between, its revision is kept as a conflict file instead of being lost.
pub fn write_outcome(lock_held: bool, pre_match: bool, replaced_match: bool) -> i32 {
    if !lock_held {
        WRITE_BUSY
    } else if !pre_match {
        WRITE_REMOTE_CHANGED
    } else if replaced_match {
        WRITE_OK
    } else {
        WRITE_CONFLICT_KEPT
    }
}

/// A lock file older than this is left over from a crash and may be removed.
pub const SYNC_LOCK_STALE_MS: i64 = 120_000;

pub fn lock_stale(age_ms: i64) -> bool {
    age_ms >= SYNC_LOCK_STALE_MS
}

/// Name for a competing revision kept beside the sync file, e.g. Project-X.conflict-20261213T184500Z-ab12cd34.pxprofile.
pub fn conflict_name(stamp: &str, tag: &str) -> Option<String> {
    let ok = |s: &str, max: usize| {
        !s.is_empty() && s.len() <= max && s.bytes().all(|b| b.is_ascii_alphanumeric())
    };
    (ok(stamp, 20) && ok(tag, 12)).then(|| format!("Project-X.conflict-{stamp}-{tag}.pxprofile"))
}

// ----- FFI -----

#[no_mangle]
pub extern "C" fn px_save_backoff_ms(failures: u32) -> u64 {
    save_backoff_ms(failures)
}

#[no_mangle]
pub extern "C" fn px_save_due(
    dirty: i32,
    locked: i32,
    failures: u32,
    now_ms: i64,
    retry_at_ms: i64,
    seconds: u64,
) -> i32 {
    flag(save_due(
        dirty != 0,
        locked != 0,
        failures,
        now_ms,
        retry_at_ms,
        seconds,
    ))
}

/// Pending cleanup list after an attempt. All three lists use the format of pending_join.
///
/// # Safety
/// Inputs must be null or null-terminated UTF-8. Free the result with px_string_free.
#[no_mangle]
pub unsafe extern "C" fn px_cleanup_pending(
    pending: *const c_char,
    attempted: *const c_char,
    failed: *const c_char,
) -> *mut c_char {
    let next = pending_after(
        &parse(text(pending)),
        &parse(text(attempted)),
        &parse(text(failed)),
    );
    out_string(Some(join(&next)))
}

#[no_mangle]
pub extern "C" fn px_exit_cleanup(clear_exit: i32, main_window: i32, private: i32) -> i32 {
    flag(exit_cleanup_needed(
        clear_exit != 0,
        main_window != 0,
        private != 0,
    ))
}

#[no_mangle]
pub extern "C" fn px_closed_keep(when: i64, since: i64, until: i64, everything: i32) -> i32 {
    flag(closed_keep(when, since, until, everything != 0))
}

/// # Safety
/// Op must be null or null-terminated UTF-8.
#[no_mangle]
pub unsafe extern "C" fn px_sync_guard(
    op: *const c_char,
    self_syncing: i32,
    other_syncing: i32,
) -> i32 {
    sync_guard(text(op), self_syncing != 0, other_syncing != 0)
}

#[no_mangle]
pub extern "C" fn px_sync_step(remote: i32, changed: i32, pending: i32, salt_ok: i32) -> i32 {
    sync_step(remote != 0, changed != 0, pending != 0, salt_ok != 0)
}

#[no_mangle]
pub extern "C" fn px_sync_revision_ok(incoming: i64, current: i64) -> i32 {
    flag(revision_ok(incoming, current))
}

/// The next revision, or -1 on overflow.
#[no_mangle]
pub extern "C" fn px_sync_next_revision(current: i64) -> i64 {
    next_revision(current).unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn px_sync_write_outcome(
    lock_held: i32,
    pre_match: i32,
    replaced_match: i32,
) -> i32 {
    write_outcome(lock_held != 0, pre_match != 0, replaced_match != 0)
}

#[no_mangle]
pub extern "C" fn px_sync_lock_stale(age_ms: i64) -> i32 {
    flag(lock_stale(age_ms))
}

/// # Safety
/// Both inputs must be null or null-terminated UTF-8. Free the result with px_string_free.
#[no_mangle]
pub unsafe extern "C" fn px_sync_conflict_name(
    stamp: *const c_char,
    tag: *const c_char,
) -> *mut c_char {
    out_string(conflict_name(text(stamp), text(tag)))
}

#[cfg(test)]
mod tests {
    use super::*;

    fn v(items: &[&str]) -> Vec<String> {
        items.iter().map(|s| s.to_string()).collect()
    }

    #[test]
    fn failed_save_keeps_retrying_with_backoff() {
        assert_eq!(save_backoff_ms(0), 0);
        assert_eq!(save_backoff_ms(1), 5_000);
        assert_eq!(save_backoff_ms(2), 10_000);
        assert_eq!(save_backoff_ms(4), 40_000);
        assert_eq!(save_backoff_ms(7), 300_000);
        assert_eq!(save_backoff_ms(40), 300_000);
        // A failed write with no further edits is retried once the backoff has passed, even off the 5 s beat.
        assert!(!save_due(true, false, 1, 1_000, 5_000, 3));
        assert!(save_due(true, false, 1, 5_000, 5_000, 3));
        assert!(save_due(true, false, 0, 0, 0, 10));
        assert!(!save_due(true, false, 0, 0, 0, 11));
        assert!(!save_due(false, false, 1, 9_999, 0, 10));
        assert!(!save_due(true, true, 1, 9_999, 0, 10));
    }

    #[test]
    fn cleanup_survives_failed_and_locked_exits() {
        let all = v(&["", "Work", "Shop"]);
        // Locked exit: nothing attempted, everything pending.
        assert_eq!(pending_after(&[], &[], &all), all);
        // One container failed: only it stays pending; the others were cleared.
        assert_eq!(pending_after(&[], &all, &v(&["Work"])), v(&["Work"]));
        // Retry at startup: success clears it, failure keeps it, unrelated pending entries are kept.
        assert_eq!(
            pending_after(&v(&["Work", "Old"]), &v(&["Work"]), &[]),
            v(&["Old"])
        );
        assert_eq!(
            pending_after(&v(&["Work"]), &v(&["Work"]), &v(&["Work"])),
            v(&["Work"])
        );
        assert!(exit_cleanup_needed(true, true, false));
        assert!(!exit_cleanup_needed(true, false, false));
        assert!(!exit_cleanup_needed(true, true, true));
    }

    #[test]
    fn cleanup_lists_round_trip_through_ffi_text() {
        let list = v(&["", "Work"]);
        let text = join(&list);
        assert_eq!(parse(&text), list);
        assert_eq!(parse(""), Vec::<String>::new());
        assert_eq!(parse(&join(&v(&[""]))), v(&[""]));
        assert_eq!(parse("A\nA\nB"), v(&["A", "B"]));
        let p = std::ffi::CString::new(join(&list)).unwrap();
        let none = std::ffi::CString::new("").unwrap();
        let failed = std::ffi::CString::new("Work").unwrap();
        let out = unsafe { px_cleanup_pending(none.as_ptr(), p.as_ptr(), failed.as_ptr()) };
        assert_eq!(unsafe { crate::text(out) }, "Work");
        unsafe { crate::px_string_free(out) };
    }

    #[test]
    fn closed_tabs_follow_the_clear_range() {
        assert!(!closed_keep(50, 0, 100, true));
        assert!(!closed_keep(50, 10, 100, false));
        assert!(closed_keep(5, 10, 100, false));
        assert!(closed_keep(105, 10, 100, false));
    }

    #[test]
    fn sync_rules() {
        assert_eq!(sync_guard("import", false, true), GUARD_OTHER);
        assert_eq!(sync_guard("sync", false, true), GUARD_OTHER);
        assert_eq!(sync_guard("import", true, true), GUARD_SELF);
        assert_eq!(sync_guard("export", true, true), GUARD_OK);
        assert_eq!(sync_guard("import", false, false), GUARD_OK);
        assert_eq!(sync_step(true, true, false, true), STEP_CONFLICT);
        assert_eq!(sync_step(true, true, true, true), STEP_INCOMING);
        assert_eq!(sync_step(true, false, false, false), STEP_CONFLICT);
        assert_eq!(sync_step(true, false, false, true), STEP_INCOMING);
        assert_eq!(sync_step(false, true, false, true), STEP_PUBLISH);
        assert_eq!(sync_step(false, false, true, true), STEP_IDLE);
        assert!(revision_ok(5, 4) && !revision_ok(4, 4) && !revision_ok(3, 4));
        assert_eq!(next_revision(4), Some(5));
        assert_eq!(next_revision(i64::MAX), None);
        assert_eq!(next_revision(-5), None);
    }

    #[test]
    fn two_writers_from_the_same_revision() {
        // Writer A wins the lock and replaces the file. Writer B then sees a different digest and does not write.
        assert_eq!(write_outcome(true, true, true), WRITE_OK);
        assert_eq!(write_outcome(true, false, false), WRITE_REMOTE_CHANGED);
        // An older copy without the lock slipped in between check and replace: its revision is kept, not lost.
        assert_eq!(write_outcome(true, true, false), WRITE_CONFLICT_KEPT);
        assert_eq!(write_outcome(false, true, true), WRITE_BUSY);
        assert!(lock_stale(120_000) && !lock_stale(119_999));
        assert_eq!(
            conflict_name("20261213T184500Z", "ab12cd34").as_deref(),
            Some("Project-X.conflict-20261213T184500Z-ab12cd34.pxprofile")
        );
        assert_eq!(conflict_name("../x", "a"), None);
        assert_eq!(conflict_name("", "a"), None);
    }
}
