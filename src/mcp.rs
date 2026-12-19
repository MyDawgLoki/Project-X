use crate::pipe::{self, Handle};
use std::{
    ffi::{c_char, CStr},
    fs::File,
    io::Write,
    os::windows::io::{AsRawHandle, FromRawHandle},
    ptr,
};
#[repr(C)]
struct Attributes {
    size: u32,
    descriptor: Handle,
    inherit: i32,
}
#[link(name = "kernel32")]
extern "system" {
    fn CreateNamedPipeW(
        name: *const u16,
        mode: u32,
        flags: u32,
        count: u32,
        out: u32,
        input: u32,
        timeout: u32,
        sa: *const Attributes,
    ) -> Handle;
    fn ConnectNamedPipe(h: Handle, overlap: Handle) -> i32;

}
#[link(name = "advapi32")]
extern "system" {
    fn ConvertStringSecurityDescriptorToSecurityDescriptorW(
        s: *const u16,
        revision: u32,
        out: *mut Handle,
        len: *mut u32,
    ) -> i32;
}
#[link(name = "ole32")]
extern "system" {
    fn CoTaskMemFree(p: Handle);
}
#[link(name = "kernel32")]
extern "system" {
    fn PeekNamedPipe(
        h: Handle,
        b: Handle,
        n: u32,
        read: Handle,
        available: *mut u32,
        left: Handle,
    ) -> i32;
}
fn wide(s: &str) -> Vec<u16> {
    s.encode_utf16().chain(Some(0)).collect()
}
// Length -1 releases the managed session, -2 reports listener failure, 0 polls a pending tool.
type Dispatch = extern "C" fn(*const u8, i32, *mut i32, *mut usize) -> *mut c_char;
fn serve(mut channel: File, dispatch: Dispatch, test: bool) {
    use std::io::Read;
    use std::time::{Duration, Instant};
    if !pipe::verified(channel.as_raw_handle(), false, 0) {
        return;
    }
    let mut state = 0;
    let mut token = 0;
    let mut buf = [0u8; 8192];
    let mut frame = Vec::new();
    let mut last = Instant::now();
    let mut started = last;
    let mut pending = false;
    let mut send = |file: &mut File, data: &[u8], pending: &mut bool| -> std::io::Result<()> {
        let previous = state;
        let reply = dispatch(data.as_ptr(), data.len() as i32, &mut state, &mut token);
        if reply.is_null() {
            return Err(std::io::Error::other("Session closed"));
        }
        let bytes = unsafe { CStr::from_ptr(reply).to_bytes().to_vec() };
        unsafe { CoTaskMemFree(reply.cast()) };
        // Internal control records are never sent to MCP stdout.
        if previous != state {
            file.write_all(&[1, state as u8])?;
            file.write_all(data)?;
            file.write_all(b"\n")?;
        }
        if bytes == [2] {
            *pending = true;
            return Ok(());
        }
        if !bytes.is_empty() {
            if data.is_empty() {
                *pending = false;
            }
            file.write_all(&bytes)?;
            file.write_all(b"\n")?;
        }
        Ok(())
    };
    'session: loop {
        let mut available = 0;
        let null = ptr::null_mut();
        if unsafe { PeekNamedPipe(channel.as_raw_handle(), null, 0, null, &mut available, null) }
            == 0
        {
            break;
        }
        if !pending && last.elapsed() > Duration::from_secs(if test { 1 } else { 300 })
            || (!frame.is_empty() && started.elapsed() > Duration::from_secs(10))
        {
            break;
        }
        if available > 0 {
            let size = buf.len().min(available as usize);
            let Ok(count) = channel.read(&mut buf[..size]) else {
                break;
            };
            if count == 0 {
                break;
            }
            for &byte in &buf[..count] {
                if byte == b'\n' {
                    if frame.is_empty() {
                        let _ = channel.flush();
                        break 'session;
                    }
                    if send(&mut channel, &frame, &mut pending).is_err() {
                        break 'session;
                    }
                    frame.clear();
                    last = Instant::now();
                } else {
                    if frame.is_empty() {
                        started = Instant::now();
                    }
                    if byte == 0 || frame.len() as u64 >= pipe::MAX {
                        break 'session;
                    }
                    frame.push(byte);
                }
            }
        }
        if pending && send(&mut channel, &[], &mut pending).is_err() {
            break;
        }
        if available == 0 {
            std::thread::sleep(Duration::from_millis(if pending { 10 } else { 30 }));
        }
    }
    dispatch(ptr::null(), -1, &mut state, &mut token);
}
// The root browser owns this listener until process exit. Each connection has independent MCP state.
#[no_mangle]
pub unsafe extern "C" fn px_mcp_start(sid: *const c_char, test: u32, dispatch: Dispatch) -> i32 {
    let Some(path) = pipe::endpoint(test) else {
        return 0;
    };
    let Ok(user) = CStr::from_ptr(sid).to_str() else {
        return 0;
    };
    let acl = wide(user);
    std::thread::Builder::new()
        .spawn(move || {
            let mut first = true;
            let report = || {
                dispatch(ptr::null(), -2, &mut 0, &mut 0);
            };
            let mut failures = 0;
            let mut descriptor = ptr::null_mut();
            if ConvertStringSecurityDescriptorToSecurityDescriptorW(
                acl.as_ptr(),
                1,
                &mut descriptor,
                ptr::null_mut(),
            ) == 0
            {
                report();
                return;
            }
            let attr = Attributes {
                size: std::mem::size_of::<Attributes>() as u32,
                descriptor,
                inherit: 0,
            };
            loop {
                // Duplex, first-instance protection, byte mode and PIPE_REJECT_REMOTE_CLIENTS.
                let h = CreateNamedPipeW(
                    wide(&path).as_ptr(),
                    if first { 0x80003 } else { 3 },
                    8,
                    32,
                    65536,
                    65536,
                    0,
                    &attr,
                );
                if h as isize == -1 {
                    if std::io::Error::last_os_error().raw_os_error() == Some(231) {
                        std::thread::sleep(std::time::Duration::from_millis(100));
                        continue;
                    }
                    failures += 1;
                    if failures == 1 {
                        report();
                    }
                    std::thread::sleep(std::time::Duration::from_millis(if failures < 10 {
                        300
                    } else {
                        5000
                    }));
                    continue;
                }
                failures = 0;
                first = false;
                let file = File::from_raw_handle(h);
                if ConnectNamedPipe(h, ptr::null_mut()) == 0
                    && std::io::Error::last_os_error().raw_os_error() != Some(535)
                {
                    continue;
                }
                let _ = std::thread::Builder::new().spawn(move || serve(file, dispatch, test != 0));
            }
        })
        .is_ok() as i32
}
fn route(state: &mut i32, method: &[u8]) -> i32 {
    match method {
        b"ping" => 1,
        b"initialize" if *state == 0 => {
            *state = 1;
            2
        }
        b"notifications/initialized" if *state == 1 => {
            *state = 2;
            3
        }
        b"tools/list" if *state == 2 => 4,
        b"tools/call" if *state == 2 => 5,
        _ if *state != 2 => -32001,
        _ => -32601,
    }
}
#[no_mangle]
pub unsafe extern "C" fn px_mcp_route(state: *mut i32, method: *const c_char) -> i32 {
    route(&mut *state, CStr::from_ptr(method).to_bytes())
}
#[test]
fn require_handshake() {
    let mut s = 0;
    assert_eq!(route(&mut s, b"tools/call"), -32001);
    assert_eq!(route(&mut s, b"initialize"), 2);
    assert_eq!(route(&mut s, b"tools/list"), -32001);
    assert_eq!(route(&mut s, b"notifications/initialized"), 3);
    assert_eq!(route(&mut s, b"tools/call"), 5);
    assert_eq!(route(&mut s, b"eval"), -32601);
}
