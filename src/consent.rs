//! Windows Hello for desktop HWNDs. Constants follow the Windows SDK's
//! UserConsentVerifierInterop.idl and windows.security.credentials.ui.h.
use std::{
    ffi::c_void,
    ptr::null_mut,
    time::{Duration, Instant},
};

type Raw = *mut c_void;
#[repr(C)]
struct Guid(u32, u16, u16, [u8; 8]);
const FACTORY: Guid = Guid(
    0x39e050c3,
    0x4e74,
    0x441a,
    [0x8d, 0xc0, 0xb8, 0x11, 0x04, 0xdf, 0x94, 0x9c],
);
const OP: Guid = Guid(
    0xfd596ffd,
    0x2318,
    0x558f,
    [0x9d, 0xbe, 0xd2, 0x1d, 0xf4, 0x37, 0x64, 0xa5],
);
const INFO: Guid = Guid(0x00000036, 0, 0, [0xc0, 0, 0, 0, 0, 0, 0, 0x46]);

#[link(name = "runtimeobject")]
extern "system" {
    fn WindowsCreateString(s: *const u16, length: u32, out: *mut Raw) -> i32;
    fn WindowsDeleteString(s: Raw) -> i32;
    fn RoGetActivationFactory(class: Raw, iid: *const Guid, out: *mut Raw) -> i32;
    fn RoInitialize(mode: u32) -> i32;
    fn RoUninitialize();
}

struct Text(Raw);
impl Text {
    fn new(value: &str) -> Option<Self> {
        let wide: Vec<_> = value.encode_utf16().collect();
        let mut out = null_mut();
        let hr = unsafe { WindowsCreateString(wide.as_ptr(), wide.len() as u32, &mut out) };
        (hr >= 0).then(|| Self(out))
    }
}
impl Drop for Text {
    fn drop(&mut self) {
        unsafe {
            WindowsDeleteString(self.0);
        }
    }
}
struct Object(Raw);
impl Object {
    // The object is obtained for a fixed interface ID above. Every WinRT object
    // starts with IUnknown (3 slots), then IInspectable (3 slots).
    unsafe fn slot(&self, index: usize) -> Raw {
        let table = *(self.0 as *const *const Raw);
        *table.add(index)
    }
    fn number(&self, index: usize) -> Option<i32> {
        let mut value = -1;
        unsafe {
            let get: extern "system" fn(Raw, *mut i32) -> i32 =
                std::mem::transmute(self.slot(index));
            (get(self.0, &mut value) >= 0).then_some(value)
        }
    }
}
impl Drop for Object {
    fn drop(&mut self) {
        unsafe {
            let release: extern "system" fn(Raw) -> u32 = std::mem::transmute(self.slot(2));
            release(self.0);
        }
    }
}
unsafe fn verify(window: isize) -> Option<bool> {
    let name = Text::new("Windows.Security.Credentials.UI.UserConsentVerifier")?;
    let message = Text::new("Verify access to your Project-X vault")?;
    let mut raw = null_mut();
    if RoGetActivationFactory(name.0, &FACTORY, &mut raw) < 0 || raw.is_null() {
        return None;
    }
    let factory = Object(raw);
    let begin: extern "system" fn(Raw, isize, Raw, *const Guid, *mut Raw) -> i32 =
        std::mem::transmute(factory.slot(6));
    let mut operation = null_mut();
    if begin(factory.0, window, message.0, &OP, &mut operation) < 0 || operation.is_null() {
        return None;
    }
    let op = Object(operation);
    let query: extern "system" fn(Raw, *const Guid, *mut Raw) -> i32 =
        std::mem::transmute(op.slot(0));
    let mut info = null_mut();
    if query(op.0, &INFO, &mut info) < 0 || info.is_null() {
        return None;
    }
    let status = Object(info);
    let start = Instant::now();
    while status.number(7)? == 0 {
        if start.elapsed() > Duration::from_secs(90) {
            return None;
        }
        std::thread::sleep(Duration::from_millis(90));
    }
    Some(status.number(7)? == 1 && op.number(8)? == 0)
}

#[no_mangle]
pub extern "C" fn consent(window: isize) -> i32 {
    if window == 0 {
        return 0;
    }
    unsafe {
        if RoInitialize(1) < 0 {
            return 0;
        }
        let ok = verify(window).unwrap_or(false);
        RoUninitialize();
        i32::from(ok)
    }
}
