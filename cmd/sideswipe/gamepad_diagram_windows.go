package main

import (
	_ "embed"
	"image/color"

	"fyne.io/fyne/v2"
	"fyne.io/fyne/v2/canvas"
	"fyne.io/fyne/v2/container"
	"fyne.io/fyne/v2/theme"
	"fyne.io/fyne/v2/widget"
)

//go:embed control-xbox-white.jpg
var xboxControllerPhoto []byte

const (
	gamepadDiagramWidth  = 792
	gamepadDiagramHeight = 475
	gamepadFieldWidth    = 136
	gamepadPhotoWidth    = 490
	gamepadPhotoHeight   = gamepadPhotoWidth * 382.0 / 547
	gamepadPhotoX        = (gamepadDiagramWidth - gamepadPhotoWidth) / 2
	gamepadPhotoY        = 80
	gamepadRightRail     = gamepadDiagramWidth - gamepadFieldWidth
	gamepadBottomRail    = gamepadDiagramHeight - 60
)

// The target coordinates are fractions of the embedded photo's dimensions.
var gamepadControls = [...]struct {
	name, label      string
	x, y             float32
	targetX, targetY float32
}{
	{"LEFT_SHOULDER", "LB", 0, 63, .19, .117},
	{"LT", "LT", 0, 0, .23, .04},
	{"BACK", "View", 190, 0, .43, .28},
	{"LEFT_THUMB", "L3", 0, 132, .247, .28},
	{"DPAD_UP", "Cruceta arriba", 0, 211, .373, .45},
	{"DPAD_DOWN", "Cruceta abajo", 182, gamepadBottomRail, .373, .59},
	{"DPAD_LEFT", "Cruceta izquierda", 0, 274, .317, .51},
	{"DPAD_RIGHT", "Cruceta derecha", 0, 337, .431, .51},
	{"RIGHT_SHOULDER", "RB", gamepadRightRail, 63, .81, .117},
	{"RT", "RT", gamepadRightRail, 0, .77, .04},
	{"START", "Menu", 455, 0, .574, .28},
	{"RIGHT_THUMB", "R3", 462, gamepadBottomRail, .63, .50},
	{"Y", "Y", gamepadRightRail, 126, .754, .19},
	{"X", "X", gamepadRightRail, 195, .689, .28},
	{"B", "B", gamepadRightRail, 264, .821, .287},
	{"A", "A", gamepadRightRail, 333, .755, .38},
}

type gamepadDiagramLayout struct {
	photo  *canvas.Image
	fields [len(gamepadControls)]fyne.CanvasObject
	links  [len(gamepadControls)]*canvas.Line
}

func newGamepadDiagram(entries [len(gamepadControls)]*widget.Entry, language launcherLanguage) *fyne.Container {
	photo := canvas.NewImageFromResource(fyne.NewStaticResource("control-xbox-white.jpg", xboxControllerPhoto))
	photo.FillMode = canvas.ImageFillContain
	diagram := &gamepadDiagramLayout{photo: photo}
	objects := []fyne.CanvasObject{photo}
	for i := range entries {
		link := canvas.NewLine(color.NRGBA{R: 69, G: 111, B: 165, A: 255})
		link.StrokeWidth = 1.3
		diagram.links[i] = link
		objects = append(objects, link)
	}
	for i := range gamepadControls {
		caption := canvas.NewText(gamepadControlLabel(i, language), theme.Color(theme.ColorNameForeground))
		caption.TextStyle.Bold = true
		field := container.NewVBox(caption, entries[i])
		diagram.fields[i] = field
		objects = append(objects, field)
	}
	return container.New(diagram, objects...)
}

func gamepadControlLabel(index int, language launcherLanguage) string {
	control := gamepadControls[index]
	switch control.name {
	case "DPAD_UP":
		return language.text("D-pad up", control.label)
	case "DPAD_DOWN":
		return language.text("D-pad down", control.label)
	case "DPAD_LEFT":
		return language.text("D-pad left", control.label)
	case "DPAD_RIGHT":
		return language.text("D-pad right", control.label)
	}
	return control.label
}

func (*gamepadDiagramLayout) MinSize([]fyne.CanvasObject) fyne.Size {
	return fyne.NewSize(gamepadDiagramWidth, gamepadDiagramHeight)
}

func (d *gamepadDiagramLayout) Layout(_ []fyne.CanvasObject, available fyne.Size) {
	center := fyne.Max(0, (available.Width-gamepadDiagramWidth)/2)
	photoPosition := fyne.NewPos(center+gamepadPhotoX, gamepadPhotoY)
	d.photo.Move(photoPosition)
	d.photo.Resize(fyne.NewSize(gamepadPhotoWidth, gamepadPhotoHeight))
	for i, callout := range gamepadControls {
		field := d.fields[i]
		height := field.MinSize().Height
		position := fyne.NewPos(center+callout.x, callout.y)
		field.Move(position)
		field.Resize(fyne.NewSize(gamepadFieldWidth, height))

		start := position.AddXY(gamepadFieldWidth/2, height)
		switch {
		case callout.y == gamepadBottomRail:
			start = position.AddXY(gamepadFieldWidth/2, 0)
		case callout.y != 0 && callout.x == 0:
			start = position.AddXY(gamepadFieldWidth, height-17)
		case callout.y != 0 && callout.x == gamepadRightRail:
			start = position.AddXY(0, height-17)
		}
		link := d.links[i]
		link.Position1 = start
		link.Position2 = photoPosition.AddXY(callout.targetX*gamepadPhotoWidth, callout.targetY*gamepadPhotoHeight)
		link.Refresh()
	}
}
