package main

import (
	"fmt"
	"syscall"
	"unsafe"

	"golang.org/x/sys/windows"
)

var (
	cfgmgr                       = windows.NewLazySystemDLL("cfgmgr32.dll")
	registerDeviceNotification   = cfgmgr.NewProc("CM_Register_Notification")
	unregisterDeviceNotification = cfgmgr.NewProc("CM_Unregister_Notification")
)

// CM_NOTIFY_FILTER's largest union member is a 200-character device instance ID.
type deviceNotificationFilter struct {
	size, flags, filterType, reserved uint32
	data                              [400]byte
}

func watchGamepadDevices(changed func()) (func(), error) {
	filter := deviceNotificationFilter{size: uint32(unsafe.Sizeof(deviceNotificationFilter{})), flags: 1}
	callback := syscall.NewCallback(func(_ uintptr, _ uintptr, action uint32, _ uintptr, _ uint32) uintptr {
		if action == 0 || action == 1 {
			changed()
		}
		return 0
	})
	var handle uintptr
	result, _, _ := registerDeviceNotification.Call(uintptr(unsafe.Pointer(&filter)), 0, callback, uintptr(unsafe.Pointer(&handle)))
	if result != 0 {
		return nil, fmt.Errorf("register device notifications: Windows error %d", result)
	}
	return func() { unregisterDeviceNotification.Call(handle) }, nil
}
