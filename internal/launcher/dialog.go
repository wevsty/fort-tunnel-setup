//go:build windows

package launcher

import "golang.org/x/sys/windows"

// ShowError displays a blocking error dialog.
func ShowError(err error) {
	showDialog(err.Error(), "fort-tunnel", windows.MB_OK|windows.MB_ICONERROR)
}

// ShowInfo displays a blocking information dialog.
func ShowInfo(text string) {
	showDialog(text, "fort-tunnel", windows.MB_OK|windows.MB_ICONINFORMATION)
}

func showDialog(text, caption string, flags uint32) {
	textPtr, err := windows.UTF16PtrFromString(text)
	if err != nil {
		return
	}
	captionPtr, err := windows.UTF16PtrFromString(caption)
	if err != nil {
		return
	}
	_, _ = windows.MessageBox(0, textPtr, captionPtr, flags)
}
