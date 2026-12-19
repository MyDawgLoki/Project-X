//! Performance panel engine: limiter settings, gauges and the Win32 process controls behind the RAM Cleaner
//! and the CPU Limiter (working-set trimming, Job Object CPU hard caps and the priority fallback).
use crate::{flag, out_string, text};
use std::ffi::c_char;

/// Math.Round in .NET rounds halves to even. Overlay sizes and slider values match it exactly.
pub fn round_even(x: f64) -> f64 {
    if (x - x.trunc()).abs() == 0.5 {
        2.0 * (x / 2.0).round()
    } else {
        x.round()
    }
}

pub const KIND_FLAG: i32 = 1;
pub const KIND_NUMBER: i32 = 2;
pub const KIND_THEME_MODE: i32 = 3;
pub const KIND_THEME_PRESET: i32 = 4;
pub const KIND_DARK_SITE: i32 = 5;
pub const KIND_CALENDAR_FEED: i32 = 6;

/// Which option keys the shell and overlay may change. Anything else is refused.
pub fn feature_kind(key: &str) -> i32 {
    match key {
        "limitRam" | "limitCpu" | "limitNet" | "railPerf" | "railCalendar" | "forceDark" => {
            KIND_FLAG
        }
        "ramTarget" | "cpuCap" | "netKbps" => KIND_NUMBER,
        "themeMode" => KIND_THEME_MODE,
        "themePreset" => KIND_THEME_PRESET,
        "darkSite" => KIND_DARK_SITE,
        "calendarFeed" => KIND_CALENDAR_FEED,
        _ => 0,
    }
}

pub fn feature_range(key: &str) -> Option<(i32, i32)> {
    match key {
        "ramTarget" => Some((256, 65536)),
        "cpuCap" => Some((10, 100)),
        "netKbps" => Some((256, 51200)),
        _ => None,
    }
}

/// A slider value: finite, rounded half-to-even and clamped to the key's range.
pub fn feature_number(key: &str, value: &str) -> Option<i32> {
    let (min, max) = feature_range(key)?;
    let v: f64 = value.trim().parse().ok()?;
    v.is_finite()
        .then(|| round_even(v).clamp(f64::from(min), f64::from(max)) as i32)
}

/// Hard cap in units of 1/100 of a percent of all processors (JOBOBJECT_CPU_RATE_CONTROL_INFORMATION).
pub fn cpu_rate(percent: i32) -> u32 {
    percent.clamp(1, 100) as u32 * 100
}

pub fn net_bytes(kbps: i32) -> i64 {
    i64::from(kbps.clamp(256, 51200)) * 1024
}

/// DevTools Network.emulateNetworkConditions parameters. Off is offline:false with -1 throughput.
pub fn net_conditions(on: bool, kbps: i32) -> String {
    let b = if on { net_bytes(kbps) } else { -1 };
    format!(
        "{{\"offline\":false,\"latency\":0,\"downloadThroughput\":{b},\"uploadThroughput\":{b}}}"
    )
}

/// Share of all processors used between two samples, 0 to 100.
pub fn cpu_percent(delta_100ns: i64, elapsed_ms: i64, processors: i32) -> i32 {
    if elapsed_ms <= 0 || processors <= 0 {
        return 0;
    }
    let used_ms = delta_100ns.max(0) as f64 / 10_000.0;
    round_even(used_ms / (elapsed_ms as f64 * f64::from(processors)) * 100.0).clamp(0.0, 100.0)
        as i32
}

/// Floating left-side overlay: padded inside the page viewport, grows with its content, never fills it.
pub fn overlay_bounds(area: [i32; 4], css: [i32; 2], scale: f64) -> [i32; 4] {
    let r = |v: f64| round_even(v) as i32;
    let pad = r(10.0 * scale);
    let max_w = (area[2] - 2 * pad).max(1);
    let max_h = (area[3] - 2 * pad).max(1);
    let w = max_w.min(r(f64::from(css[0]) * scale).max(max_w.min(r(200.0 * scale))));
    let h = max_h.min(r(f64::from(css[1]) * scale).max(max_h.min(r(80.0 * scale))));
    [area[0] + pad, area[1] + pad, w, h]
}

/// Natural content size the overlay page reports, in CSS pixels.
pub fn overlay_content(w: &str, h: &str) -> Option<(i32, i32)> {
    let w: f64 = w.trim().parse().ok()?;
    let h: f64 = h.trim().parse().ok()?;
    (w.is_finite() && h.is_finite()).then(|| {
        (
            w.ceil().clamp(160.0, 1600.0) as i32,
            h.ceil().clamp(60.0, 2400.0) as i32,
        )
    })
}

pub const ASSIGN_FAILED: i32 = 0;
pub const ASSIGN_JOB: i32 = 1;
pub const ASSIGN_PRIORITY: i32 = 2;
pub const ASSIGN_NO_ACCESS: i32 = -1;

#[cfg(windows)]
pub mod win {
    use std::ffi::c_void;
    pub type Handle = *mut c_void;
    const PROCESS_TERMINATE: u32 = 0x1;
    const PROCESS_SET_QUOTA: u32 = 0x100;
    const PROCESS_SET_INFORMATION: u32 = 0x200;
    const PROCESS_QUERY_INFORMATION: u32 = 0x400;
    const PROCESS_QUERY_LIMITED: u32 = 0x1000;
    const BELOW_NORMAL_PRIORITY: u32 = 0x4000;
    const NORMAL_PRIORITY: u32 = 0x20;
    const JOB_CPU_RATE_CONTROL: i32 = 15;
    pub const CPU_RATE_ENABLE: u32 = 0x1;
    pub const CPU_RATE_HARD_CAP: u32 = 0x4;

    #[repr(C)]
    #[derive(Default, Clone, Copy)]
    struct CpuRate {
        flags: u32,
        rate: u32,
    }
    #[repr(C)]
    #[derive(Default)]
    #[allow(dead_code)]
    struct MemoryCounters {
        cb: u32,
        page_faults: u32,
        peak_working_set: usize,
        working_set: usize,
        quota_peak_paged: usize,
        quota_paged: usize,
        quota_peak_nonpaged: usize,
        quota_nonpaged: usize,
        pagefile: usize,
        peak_pagefile: usize,
    }
    #[repr(C)]
    #[derive(Default, Clone, Copy)]
    struct FileTime {
        low: u32,
        high: u32,
    }
    impl FileTime {
        fn ticks(self) -> u64 {
            u64::from(self.high) << 32 | u64::from(self.low)
        }
    }

    #[link(name = "kernel32")]
    extern "system" {
        fn OpenProcess(access: u32, inherit: i32, pid: u32) -> Handle;
        fn CloseHandle(handle: Handle) -> i32;
        fn CreateJobObjectW(attributes: *const c_void, name: *const u16) -> Handle;
        fn SetInformationJobObject(
            job: Handle,
            class: i32,
            info: *const c_void,
            length: u32,
        ) -> i32;
        fn QueryInformationJobObject(
            job: Handle,
            class: i32,
            info: *mut c_void,
            length: u32,
            returned: *mut u32,
        ) -> i32;
        fn AssignProcessToJobObject(job: Handle, process: Handle) -> i32;
        fn SetPriorityClass(process: Handle, priority: u32) -> i32;
        fn SetProcessWorkingSetSize(process: Handle, minimum: usize, maximum: usize) -> i32;
        fn K32EmptyWorkingSet(process: Handle) -> i32;
        fn K32GetProcessMemoryInfo(
            process: Handle,
            counters: *mut MemoryCounters,
            size: u32,
        ) -> i32;
        fn GetProcessTimes(
            process: Handle,
            created: *mut FileTime,
            exited: *mut FileTime,
            kernel: *mut FileTime,
            user: *mut FileTime,
        ) -> i32;
    }

    /// An open process handle, closed when dropped.
    struct Process(Handle);
    impl Process {
        fn open(pid: u32, access: u32) -> Option<Self> {
            if pid == 0 {
                return None;
            }
            let h = unsafe { OpenProcess(access, 0, pid) };
            (!h.is_null()).then_some(Self(h))
        }
    }
    impl Drop for Process {
        fn drop(&mut self) {
            unsafe { CloseHandle(self.0) };
        }
    }

    pub fn working_set_bytes(pids: &[u32]) -> u64 {
        let mut total = 0u64;
        for &pid in pids {
            let Some(p) = Process::open(pid, PROCESS_QUERY_LIMITED) else {
                continue;
            };
            let mut c = MemoryCounters {
                cb: std::mem::size_of::<MemoryCounters>() as u32,
                ..Default::default()
            };
            if unsafe { K32GetProcessMemoryInfo(p.0, &mut c, c.cb) } != 0 {
                total += c.working_set as u64;
            }
        }
        total
    }

    pub fn cpu_time(pids: &[u32]) -> u64 {
        let mut total = 0u64;
        for &pid in pids {
            let Some(p) = Process::open(pid, PROCESS_QUERY_LIMITED) else {
                continue;
            };
            let (mut a, mut b, mut k, mut u) = (
                FileTime::default(),
                FileTime::default(),
                FileTime::default(),
                FileTime::default(),
            );
            if unsafe { GetProcessTimes(p.0, &mut a, &mut b, &mut k, &mut u) } != 0 {
                total += k.ticks() + u.ticks();
            }
        }
        total
    }

    /// EmptyWorkingSet, falling back to SetProcessWorkingSetSize(-1, -1). Pages fault back in on demand.
    pub fn trim(pids: &[u32]) -> i32 {
        let mut count = 0;
        for &pid in pids {
            let Some(p) = Process::open(pid, PROCESS_QUERY_INFORMATION | PROCESS_SET_QUOTA) else {
                continue;
            };
            if unsafe {
                K32EmptyWorkingSet(p.0) != 0
                    || SetProcessWorkingSetSize(p.0, usize::MAX, usize::MAX) != 0
            } {
                count += 1;
            }
        }
        count
    }

    pub fn job_create() -> Handle {
        unsafe { CreateJobObjectW(std::ptr::null(), std::ptr::null()) }
    }

    /// A job object handle created by job_create and borrowed for one call. Only the native boundary builds
    /// one, so the safe functions below never receive an arbitrary raw pointer.
    #[derive(Clone, Copy)]
    pub struct Job(Handle);
    impl Job {
        /// # Safety
        /// Raw must be null or a job object handle returned by job_create that has not been closed.
        pub unsafe fn borrow(raw: Handle) -> Self {
            Job(raw)
        }
        fn is_null(self) -> bool {
            self.0.is_null()
        }
    }

    /// percent 1-100 sets a hard cap; 0 or less lifts it.
    pub fn job_cap(job: Job, percent: i32) -> bool {
        if job.is_null() {
            return false;
        }
        let info = if percent > 0 {
            CpuRate {
                flags: CPU_RATE_ENABLE | CPU_RATE_HARD_CAP,
                rate: super::cpu_rate(percent),
            }
        } else {
            CpuRate::default()
        };
        unsafe {
            SetInformationJobObject(
                job.0,
                JOB_CPU_RATE_CONTROL,
                &info as *const CpuRate as *const c_void,
                8,
            ) != 0
        }
    }

    pub fn job_query(job: Job) -> Option<(u32, u32)> {
        if job.is_null() {
            return None;
        }
        let mut info = CpuRate::default();
        let ok = unsafe {
            QueryInformationJobObject(
                job.0,
                JOB_CPU_RATE_CONTROL,
                &mut info as *mut CpuRate as *mut c_void,
                8,
                std::ptr::null_mut(),
            )
        };
        (ok != 0).then_some((info.flags, info.rate))
    }

    /// Puts a web content process under the job, or lowers its priority when the job is unavailable.
    pub fn job_assign(job: Job, pid: u32, job_ready: bool) -> i32 {
        let access =
            PROCESS_SET_QUOTA | PROCESS_TERMINATE | PROCESS_SET_INFORMATION | PROCESS_QUERY_LIMITED;
        let Some(p) = Process::open(pid, access) else {
            return super::ASSIGN_NO_ACCESS;
        };
        if job_ready && !job.is_null() && unsafe { AssignProcessToJobObject(job.0, p.0) } != 0 {
            return super::ASSIGN_JOB;
        }
        if unsafe { SetPriorityClass(p.0, BELOW_NORMAL_PRIORITY) } != 0 {
            return super::ASSIGN_PRIORITY;
        }
        super::ASSIGN_FAILED
    }

    pub fn priority_normal(pid: u32) -> bool {
        Process::open(pid, PROCESS_SET_INFORMATION)
            .is_some_and(|p| unsafe { SetPriorityClass(p.0, NORMAL_PRIORITY) } != 0)
    }

    /// Takes the job by value: after this call the handle is gone and must not be used again.
    pub fn close(job: Job) -> bool {
        !job.is_null() && unsafe { CloseHandle(job.0) } != 0
    }
}

#[cfg(not(windows))]
pub mod win {
    //! Process controls exist only on Windows. Elsewhere every call reports that nothing happened.
    pub type Handle = *mut std::ffi::c_void;
    pub fn working_set_bytes(_: &[u32]) -> u64 {
        0
    }
    pub fn cpu_time(_: &[u32]) -> u64 {
        0
    }
    pub fn trim(_: &[u32]) -> i32 {
        0
    }
    #[derive(Clone, Copy)]
    pub struct Job(#[allow(dead_code)] Handle);
    impl Job {
        /// # Safety
        /// Raw must be null or a job object handle returned by job_create that has not been closed.
        pub unsafe fn borrow(raw: Handle) -> Self {
            Job(raw)
        }
    }
    pub fn job_create() -> Handle {
        std::ptr::null_mut()
    }
    pub fn job_cap(_: Job, _: i32) -> bool {
        false
    }
    pub fn job_query(_: Job) -> Option<(u32, u32)> {
        None
    }
    pub fn job_assign(_: Job, _: u32, _: bool) -> i32 {
        super::ASSIGN_NO_ACCESS
    }
    pub fn priority_normal(_: u32) -> bool {
        false
    }
    pub fn close(_: Job) -> bool {
        false
    }
}

unsafe fn pids<'a>(list: *const u32, count: usize) -> &'a [u32] {
    if list.is_null() || count == 0 {
        &[]
    } else {
        std::slice::from_raw_parts(list, count)
    }
}

/// # Safety
/// Key must be null or null-terminated UTF-8.
#[no_mangle]
pub unsafe extern "C" fn px_feature_kind(key: *const c_char) -> i32 {
    feature_kind(text(key))
}
/// # Safety
/// Key and value must be null or null-terminated UTF-8; out must be valid for one write.
#[no_mangle]
pub unsafe extern "C" fn px_feature_number(
    key: *const c_char,
    value: *const c_char,
    out: *mut i32,
) -> i32 {
    match feature_number(text(key), text(value)) {
        Some(v) if !out.is_null() => {
            *out = v;
            1
        }
        _ => 0,
    }
}
#[no_mangle]
pub extern "C" fn px_cpu_rate(percent: i32) -> u32 {
    cpu_rate(percent)
}
#[no_mangle]
pub extern "C" fn px_net_conditions(on: i32, kbps: i32) -> *mut c_char {
    out_string(Some(net_conditions(on != 0, kbps)))
}
#[no_mangle]
pub extern "C" fn px_cpu_percent(delta_100ns: i64, elapsed_ms: i64, processors: i32) -> i32 {
    cpu_percent(delta_100ns, elapsed_ms, processors)
}
/// # Safety
/// Out must be valid for four writes.
#[no_mangle]
pub unsafe extern "C" fn px_overlay_bounds(
    left: i32,
    top: i32,
    width: i32,
    height: i32,
    css_w: i32,
    css_h: i32,
    scale: f64,
    out: *mut i32,
) {
    if out.is_null() {
        return;
    }
    let r = overlay_bounds([left, top, width, height], [css_w, css_h], scale);
    std::ptr::copy_nonoverlapping(r.as_ptr(), out, 4);
}
/// # Safety
/// Inputs must be null or null-terminated UTF-8; outputs valid for one write each.
#[no_mangle]
pub unsafe extern "C" fn px_overlay_content(
    w: *const c_char,
    h: *const c_char,
    out_w: *mut i32,
    out_h: *mut i32,
) -> i32 {
    match overlay_content(text(w), text(h)) {
        Some((a, b)) if !out_w.is_null() && !out_h.is_null() => {
            *out_w = a;
            *out_h = b;
            1
        }
        _ => 0,
    }
}
/// # Safety
/// List must point to count process ids, or be null.
#[no_mangle]
pub unsafe extern "C" fn px_working_set_mb(list: *const u32, count: usize) -> i64 {
    (win::working_set_bytes(pids(list, count)) / 1_048_576) as i64
}
/// # Safety
/// List must point to count process ids, or be null.
#[no_mangle]
pub unsafe extern "C" fn px_cpu_time(list: *const u32, count: usize) -> u64 {
    win::cpu_time(pids(list, count))
}
/// # Safety
/// List must point to count process ids, or be null.
#[no_mangle]
pub unsafe extern "C" fn px_trim(list: *const u32, count: usize) -> i32 {
    win::trim(pids(list, count))
}
#[no_mangle]
pub extern "C" fn px_job_create() -> win::Handle {
    win::job_create()
}
/// # Safety
/// Job must be null or a handle from px_job_create that has not been passed to px_handle_close.
#[no_mangle]
pub unsafe extern "C" fn px_job_cap(job: win::Handle, percent: i32) -> i32 {
    flag(win::job_cap(win::Job::borrow(job), percent))
}
/// # Safety
/// Job must be null or a live handle from px_job_create. Outputs must be valid for one write each.
#[no_mangle]
pub unsafe extern "C" fn px_job_query(job: win::Handle, flags: *mut u32, rate: *mut u32) -> i32 {
    match win::job_query(win::Job::borrow(job)) {
        Some((f, r)) if !flags.is_null() && !rate.is_null() => {
            *flags = f;
            *rate = r;
            1
        }
        _ => 0,
    }
}
/// # Safety
/// Job must be null or a live handle from px_job_create.
#[no_mangle]
pub unsafe extern "C" fn px_job_assign(job: win::Handle, pid: u32, job_ready: i32) -> i32 {
    win::job_assign(win::Job::borrow(job), pid, job_ready != 0)
}
#[no_mangle]
pub extern "C" fn px_priority_normal(pid: u32) -> i32 {
    flag(win::priority_normal(pid))
}
/// # Safety
/// Handle must be null or a job handle from px_job_create, closed exactly once. The caller forgets it afterwards.
#[no_mangle]
pub unsafe extern "C" fn px_handle_close(handle: win::Handle) -> i32 {
    flag(win::close(win::Job::borrow(handle)))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn rounds_half_to_even() {
        assert_eq!(round_even(2.5), 2.0);
        assert_eq!(round_even(3.5), 4.0);
        assert_eq!(round_even(-2.5), -2.0);
        assert_eq!(round_even(2.4), 2.0);
        assert_eq!(round_even(2.6), 3.0);
    }
    #[test]
    fn feature_keys() {
        for k in [
            "limitRam",
            "limitCpu",
            "limitNet",
            "railPerf",
            "railCalendar",
            "forceDark",
        ] {
            assert_eq!(feature_kind(k), KIND_FLAG);
        }
        for k in ["ramTarget", "cpuCap", "netKbps"] {
            assert_eq!(feature_kind(k), KIND_NUMBER);
        }
        assert_eq!(feature_kind("themeMode"), KIND_THEME_MODE);
        assert_eq!(feature_kind("themePreset"), KIND_THEME_PRESET);
        assert_eq!(feature_kind("darkSite"), KIND_DARK_SITE);
        assert_eq!(feature_kind("calendarFeed"), KIND_CALENDAR_FEED);
        assert_eq!(feature_kind("evil"), 0);
        assert_eq!(feature_kind("LIMITRAM"), 0);
    }
    #[test]
    fn limiter_values_clamp() {
        assert_eq!(feature_number("cpuCap", "55"), Some(55));
        assert_eq!(feature_number("cpuCap", "5"), Some(10));
        assert_eq!(feature_number("cpuCap", "100.5"), Some(100));
        assert_eq!(feature_number("cpuCap", "54.5"), Some(54));
        assert_eq!(feature_number("netKbps", "999999"), Some(51200));
        assert_eq!(feature_number("netKbps", " 1024 "), Some(1024));
        assert_eq!(feature_number("ramTarget", "3072"), Some(3072));
        assert_eq!(feature_number("ramTarget", "1e9"), Some(65536));
        assert_eq!(feature_number("ramTarget", "-5"), Some(256));
        assert_eq!(feature_number("ramTarget", "abc"), None);
        assert_eq!(feature_number("ramTarget", "NaN"), None);
        assert_eq!(feature_number("ramTarget", "inf"), None);
        assert_eq!(feature_number("ramTarget", ""), None);
        assert_eq!(feature_number("evil", "5"), None);
    }
    #[test]
    fn cpu_rate_units() {
        assert_eq!(cpu_rate(60), 6000);
        assert_eq!(cpu_rate(0), 100);
        assert_eq!(cpu_rate(-3), 100);
        assert_eq!(cpu_rate(250), 10000);
    }
    #[test]
    fn network_limiter_conditions() {
        assert_eq!(net_bytes(1024), 1_048_576);
        assert_eq!(net_bytes(1), 256 * 1024);
        assert_eq!(net_bytes(i32::MAX), 51200 * 1024);
        assert_eq!(
            net_conditions(true, 1024),
            "{\"offline\":false,\"latency\":0,\"downloadThroughput\":1048576,\"uploadThroughput\":1048576}"
        );
        assert_eq!(
            net_conditions(false, 1024),
            "{\"offline\":false,\"latency\":0,\"downloadThroughput\":-1,\"uploadThroughput\":-1}"
        );
    }
    #[test]
    fn cpu_gauge() {
        assert_eq!(cpu_percent(10_000_000, 1000, 1), 100);
        assert_eq!(cpu_percent(5_000_000, 1000, 2), 25);
        assert_eq!(cpu_percent(80_000_000, 1000, 4), 100);
        assert_eq!(cpu_percent(-5, 1000, 4), 0);
        assert_eq!(cpu_percent(5, 0, 4), 0);
        assert_eq!(cpu_percent(5, 100, 0), 0);
    }
    #[test]
    fn overlay_sizing() {
        assert_eq!(
            overlay_bounds([100, 50, 1000, 700], [300, 200], 1.0),
            [110, 60, 300, 200]
        );
        assert_eq!(
            overlay_bounds([0, 0, 500, 400], [2000, 2000], 1.0),
            [10, 10, 480, 380]
        );
        assert_eq!(
            overlay_bounds([0, 0, 800, 600], [100, 20], 1.5),
            [15, 15, 300, 120]
        );
        assert_eq!(
            overlay_bounds([0, 0, 10, 10], [300, 200], 1.0),
            [10, 10, 1, 1]
        );
        assert_eq!(overlay_content("341.2", "100"), Some((342, 100)));
        assert_eq!(overlay_content("1", "99999"), Some((160, 2400)));
        assert_eq!(overlay_content("NaN", "1"), None);
        assert_eq!(overlay_content("x", "1"), None);
    }
    #[test]
    fn process_controls_reject_bad_input() {
        let null = unsafe { win::Job::borrow(std::ptr::null_mut()) };
        assert!(!win::job_cap(null, 50));
        assert_eq!(win::job_query(null), None);
        assert!(!win::close(null));
        assert_eq!(win::job_assign(null, 0, true), ASSIGN_NO_ACCESS);
        assert_eq!(win::working_set_bytes(&[0]), 0);
        assert_eq!(win::trim(&[0]), 0);
        assert!(!win::priority_normal(0));
        assert_eq!(unsafe { px_working_set_mb(std::ptr::null(), 4) }, 0);
    }
    #[cfg(windows)]
    #[test]
    fn own_process_accounting_and_trim() {
        let me = std::process::id();
        let mut spin = 0u64;
        for i in 0..5_000_000u64 {
            spin = spin.wrapping_add(std::hint::black_box(i * i));
        }
        assert!(spin > 0);
        assert!(win::working_set_bytes(&[me]) > 0);
        assert!(win::cpu_time(&[me]) > 0);
        assert_eq!(win::trim(&[me]), 1);
        assert!(win::working_set_bytes(&[me, me]) >= win::working_set_bytes(&[me]));
    }
    #[cfg(windows)]
    #[test]
    fn job_object_cap_round_trip() {
        // The test process is never assigned, so the cap cannot slow the test run.
        let raw = win::job_create();
        assert!(!raw.is_null());
        let job = unsafe { win::Job::borrow(raw) };
        assert!(win::job_cap(job, 60));
        assert_eq!(
            win::job_query(job),
            Some((win::CPU_RATE_ENABLE | win::CPU_RATE_HARD_CAP, 6000))
        );
        assert!(win::job_cap(job, 5));
        assert_eq!(
            win::job_query(job),
            Some((win::CPU_RATE_ENABLE | win::CPU_RATE_HARD_CAP, 500))
        );
        assert!(win::job_cap(job, 0));
        assert_eq!(win::job_query(job).map(|q| q.0), Some(0));
        assert_eq!(win::job_assign(job, u32::MAX - 3, true), ASSIGN_NO_ACCESS);
        assert!(win::close(job));
    }
}
