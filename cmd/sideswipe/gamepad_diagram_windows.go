package main

import (
	"image/color"

	"fyne.io/fyne/v2"
	"fyne.io/fyne/v2/canvas"
	"fyne.io/fyne/v2/container"
	"fyne.io/fyne/v2/theme"
	"fyne.io/fyne/v2/widget"
)

const (
	gamepadDiagramWidth  = 772
	gamepadDiagramHeight = 386
	gamepadFieldWidth    = 136
	gamepadRightRail     = gamepadDiagramWidth - gamepadFieldWidth
	gamepadBottomRail    = gamepadDiagramHeight - 60
)

// The target coordinates are fractions of the embedded photo's dimensions.
var gamepadControls = [...]struct {
	name, label      string
	x, y             float32
	targetX, targetY float32
}{
	{"LEFT_SHOULDER", "LB", 0, 55, .20, .095},
	{"LT", "LT", 0, 0, .26, .04},
	{"BACK", "View", 170, 0, .433, .322},
	{"LEFT_THUMB", "L3", 0, 110, .27, .32},
	{"DPAD_UP", "Cruceta arriba", 0, 165, .38, .465},
	{"DPAD_DOWN", "Cruceta abajo", 170, gamepadBottomRail, .38, .61},
	{"DPAD_LEFT", "Cruceta izquierda", 0, 220, .33, .54},
	{"DPAD_RIGHT", "Cruceta derecha", 0, 275, .43, .54},
	{"RIGHT_SHOULDER", "RB", gamepadRightRail, 55, .82, .095},
	{"RT", "RT", gamepadRightRail, 0, .76, .04},
	{"START", "Menu", 465, 0, .563, .322},
	{"RIGHT_THUMB", "R3", 465, gamepadBottomRail, .619, .532},
	{"Y", "Y", gamepadRightRail, 110, .73, .23},
	{"X", "X", gamepadRightRail, 165, .67, .32},
	{"B", "B", gamepadRightRail, 220, .79, .325},
	{"A", "A", gamepadRightRail, 275, .73, .415},
}

type gamepadDiagramLayout struct {
	photo  *canvas.Image
	fields [len(gamepadControls)]fyne.CanvasObject
	links  [len(gamepadControls)]*canvas.Line
}

func newGamepadDiagram(entries [len(gamepadControls)]*widget.Button, language launcherLanguage) *fyne.Container {
	photo := launcherImage("xbox-controller.png")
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
	const photoAspect = 304.0 / 203.0
	photoWidth := fyne.Min(available.Width-2*(gamepadFieldWidth+12), (available.Height-120)*photoAspect)
	photoHeight := photoWidth / photoAspect
	photoPosition := fyne.NewPos((available.Width-photoWidth)/2, (available.Height-photoHeight)/2)
	d.photo.Move(photoPosition)
	d.photo.Resize(fyne.NewSize(photoWidth, photoHeight))
	for i, callout := range gamepadControls {
		field := d.fields[i]
		height := field.MinSize().Height
		position := fyne.NewPos(
			(available.Width-gamepadFieldWidth)*callout.x/gamepadRightRail,
			(available.Height-height)*callout.y/gamepadBottomRail,
		)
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
		link.Position2 = photoPosition.AddXY(callout.targetX*photoWidth, callout.targetY*photoHeight)
		link.Refresh()
	}
}
