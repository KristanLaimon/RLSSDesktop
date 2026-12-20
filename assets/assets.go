package assets

import "embed"

// Files contains the portable launcher's artwork, fonts, and font licenses.
//
//go:embed *.png *.ttf OFL-*.txt
var Files embed.FS
