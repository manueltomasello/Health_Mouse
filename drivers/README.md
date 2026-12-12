# Mouse Stabilizer Driver Workspace

This workspace separates the kernel-mode mouse stabilizer from the WPF application.

## Safety stages

1. Install Visual Studio 2022 C++ tools and the matching Windows 10/11 WDK.
2. Build a pass-through KMDF HID filter without modifying reports.
3. Test in a virtual machine with test signing and no physical mouse dependency.
4. Add X/Y report filtering only after pass-through and unloading are proven.
5. Add an IOCTL control device, service, signing, HLK testing, and installer.

Do not install or load an unsigned experimental driver on a production machine.
