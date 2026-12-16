# Removing MSI Center

Done on a Cyborg 15 A13VE (board MS-15K1) on 2026-12-12, with MSI Center 2.0.76.0,
MSI Center SDK 3.2026.1118.01 and MSI NBFoundation Service 2.0.2611.1101.
Other models and versions may differ.

## Keep these two, or Control Deck cannot reach the hardware

| What | Why |
|---|---|
| `C:\Windows\SysWOW64\msiapcfg.dll` | Describes the firmware interface (`MSI_ACPI`, `MSI_Event`) to Windows |
| `HKLM\SYSTEM\CurrentControlSet\Services\WmiAcpi`, value `MofImagePath` = `%windir%\sysWOW64\msiapcfg.dll` | Tells Windows to use that file |

MSI's uninstallers left both in place. Back them up first anyway: the file comes
only with MSI NBFoundation Service.

## What was removed

- Store apps: MSI Center and MSI Game Bar.
- Programs: MSI Center SDK, which also uninstalls MSI NBFoundation Service.
- Services: `MSI_Center_Service`, `MSI Foundation Service`, `MSI Sendevsvc`, `Micro Star SCM`.
- Scheduled tasks: `OmApSvcBroker`, `OneDC_Updater`. Remove `OmApSvcBroker` first: it creates the other one again.
- The MSI folders in `Program Files (x86)`, `ProgramData` and `C:\`, and MSI Center's registry keys.

Not part of MSI Center, and left alone: MSI Afterburner, Nahimic (audio), Realtek and other drivers.

## The uninstaller writes to the BIOS

It sets byte 1 of the BIOS variable `MsiDCVarData` to 0. MSI Center sets it to 1 while
it is installed, and MSI's installer clears it at updates too. Two tools do this:
`ResetUEFIVariable.exe` and `ResetUEFI.exe`. Taking away only the first does not prevent it.
What the BIOS does with this byte is not known. Control Deck does not use it: the graphics
switch is byte 5, which did not change.

## Keeping it from coming back

Windows installs a small driver, "MSI Software Component Interface" (`msiswacpi.inf`, device
`ACPI\NBID0001`). When a new version of it arrives, it starts MSI's Driver Utility Installer,
which can install MSI Center again. Deleting the driver alone does not help, because Windows
Update installs it again and that starts the installer. So the device is blocked as well.

The block is a Windows policy in
`HKLM\SOFTWARE\Policies\Microsoft\Windows\DeviceInstall\Restrictions`:
`DenyDeviceIDs` = 1, `DenyDeviceIDsRetroactive` = 0, and the subkey `DenyDeviceIDs` with
`1` = `ACPI\NBID0001` and `2` = `ACPI\VEN_NBID&DEV_0001`. No other device matches.

Order that works, as Administrator:

1. Set the policy.
2. `pnputil /remove-device` for the device. With the policy on, `/delete-driver /uninstall` is refused
   while the device still uses the package.
3. `pnputil /delete-driver` for every package whose original name is `msiswacpi.inf`.

Device Manager may then list one unknown device, `ACPI\NBID0001`. That is the blocked one.
To undo, delete the `DenyDeviceIDs` value and subkey and the `DenyDeviceIDsRetroactive` value, then restart.

## One file in use by Intel's audio service

`C:\Program Files (x86)\MSI\SampleAcaDetectorDll.dll` stays behind after the uninstall. MSI registered
it with Intel(R) Audio Service (`AcaDetectorDllPath`) as a sound detector. The service holds it
open, so it can only be deleted at a restart.

## Who does what now

| MSI did | Now |
|---|---|
| Mode, Cooler Boost, fan curve, charge limit | Control Deck, put back after a start and a wake |
| Fn key actions and popups, mute lights | Control Deck |
| Graphics switch | Control Deck |
| Keyboard light level (`0xD3`, `80` off to `83` brightest) | Control Deck, also off on battery if you like. The keyboard light key itself works in the firmware |
| Battery calibration | Control Deck, with the charger unplugged by hand. MSI drains with the charger connected by setting `0xBF`, which Control Deck does not write |
| Windows key lock, Win/Fn swap, USB power share | Nobody |
| Driver and BIOS updates | Windows Update, or by hand from MSI's support page |

## Checked after a full shutdown

On 2026-12-12, after a full power-off and a cold start:

- Control Deck reached the firmware, and the charge limit was still 80%.
- Bit 0 of `0xD9` ("MSI software installed"), which MSI set at every start and wake, was still set
  with nothing setting it. Control Deck only reads it. It has not been checked after a long time
  without power or after sleep. If the Fn keys ever stop working, look there first: Settings, Fn keys
  shows it as "MSI's software flag".
- The leftover file and folder were gone, and Intel(R) Audio Service was running without them.
- The blocked device showed as one unknown device with an error, as expected.
