package main

import (
	"image/color"
	"net/url"
	"strings"

	"fyne.io/fyne/v2"
	"fyne.io/fyne/v2/canvas"
	"fyne.io/fyne/v2/container"
	"fyne.io/fyne/v2/dialog"
	"fyne.io/fyne/v2/theme"
	"fyne.io/fyne/v2/widget"

	"rlsideswipe/assets"
)

var (
	menuBlue   = color.NRGBA{R: 42, G: 53, B: 88, A: 255}
	panelBlack = color.NRGBA{R: 10, G: 10, B: 10, A: 255}
	linkBlue   = color.NRGBA{R: 26, G: 168, B: 255, A: 255}
	rajdhani   = launcherAsset("Rajdhani-Bold.ttf")
)

type launcherTheme struct{ fyne.Theme }

func (t launcherTheme) Color(name fyne.ThemeColorName, _ fyne.ThemeVariant) color.Color {
	switch name {
	case theme.ColorNameBackground:
		return color.Black
	case theme.ColorNameOverlayBackground, theme.ColorNameMenuBackground:
		return panelBlack
	case theme.ColorNameButton, theme.ColorNamePrimary, theme.ColorNameInputBackground, theme.ColorNameInputBorder:
		return menuBlue
	case theme.ColorNameHyperlink, theme.ColorNameFocus:
		return linkBlue
	case theme.ColorNameSeparator:
		return color.NRGBA{R: 35, G: 81, B: 110, A: 255}
	case theme.ColorNameDisabled:
		return color.NRGBA{R: 169, G: 177, B: 196, A: 255}
	case theme.ColorNameShadow:
		return color.NRGBA{A: 220}
	default:
		return t.Theme.Color(name, theme.VariantDark)
	}
}

func (t launcherTheme) Font(style fyne.TextStyle) fyne.Resource {
	switch {
	case style.Monospace, style.Italic, style.Symbol:
		return t.Theme.Font(style)
	default:
		return rajdhani
	}
}

func (t launcherTheme) Size(name fyne.ThemeSizeName) float32 {
	switch name {
	case theme.SizeNameText:
		return 16
	case theme.SizeNameInputRadius:
		return 10
	case theme.SizeNameSeparatorThickness:
		return 4
	default:
		return t.Theme.Size(name)
	}
}

type launcherPlacement struct {
	object              fyne.CanvasObject
	x, y, width, height float32
}

type launcherLayout struct {
	minimum    fyne.Size
	placements []launcherPlacement
}

func (l launcherLayout) MinSize(_ []fyne.CanvasObject) fyne.Size { return l.minimum }

func (l launcherLayout) Layout(_ []fyne.CanvasObject, size fyne.Size) {
	for _, p := range l.placements {
		p.object.Move(fyne.NewPos(p.x*size.Width, p.y*size.Height))
		p.object.Resize(fyne.NewSize(p.width*size.Width, p.height*size.Height))
	}
}

func launcherScreen(minimum fyne.Size, placements ...launcherPlacement) *fyne.Container {
	objects := make([]fyne.CanvasObject, 0, len(placements))
	for _, p := range placements {
		objects = append(objects, p.object)
	}
	return container.New(launcherLayout{minimum, placements}, objects...)
}

func loadingScreen() fyne.CanvasObject {
	message := launcherHeading("Loading engine and dependencies…", 27)
	message.Alignment = fyne.TextAlignCenter
	return launcherScreen(fyne.NewSize(860, 520),
		launcherPlacement{canvas.NewRectangle(color.Black), 0, 0, 1, 1},
		launcherPlacement{launcherImage("desktop-logo.png"), .248, .153, .466, .384},
		launcherPlacement{launcherImage("loading-track.png"), .21, .558, .56, .193},
		launcherPlacement{message, .16, .76, .64, .08},
	)
}

func mainMenu(setup, options, play, about, credits fyne.CanvasObject) fyne.CanvasObject {
	background := launcherImage("arena.png")
	background.FillMode = canvas.ImageFillStretch
	return launcherScreen(fyne.NewSize(860, 520),
		launcherPlacement{background, 0, 0, 1, 1},
		launcherPlacement{launcherImage("desktop-logo.png"), .023, .075, .382, .326},
		launcherPlacement{setup, .45, .035, .53, .15},
		launcherPlacement{container.NewVScroll(options), .45, .19, .53, .61},
		launcherPlacement{play, .438, .814, .137, .072},
		launcherPlacement{about, .882, .83, .098, .064},
		launcherPlacement{credits, .505, .924, .475, .076},
	)
}

const officialDownloadURL = "https://github.com/KristanLaimon/RLSSDesktop"

func showWelcome(window fyne.Window, language launcherLanguage, acknowledge func() error) {
	text := language.text
	var modal *widget.PopUp
	closeButton := widget.NewButton(text("Close", "Cerrar"), func() {
		if err := acknowledge(); err != nil {
			message := dialog.NewError(err, window)
			message.SetDismissText(text("Close", "Cerrar"))
			message.Show()
			return
		}
		modal.Hide()
	})
	link := launcherLink(officialDownloadURL, officialDownloadURL)
	body := container.NewVBox(
		launcherHeading(text("BE CAREFUL", "TEN CUIDADO"), 28),
		launcherParagraph(text("Make sure you downloaded this from the official project repository.",
			"Asegúrate de haber descargado la aplicación desde el repositorio oficial.")),
		link,
		launcherParagraph(text("It's the only official download site. If you paid for this, you were scammed. Downloads from other sources may contain malware.",
			"Es el único sitio oficial de descarga. Si pagaste por la aplicación, te estafaron. Las descargas de otros sitios pueden contener malware.")),
		container.NewCenter(closeButton),
	)
	modal = widget.NewModalPopUp(container.NewPadded(body), window.Canvas())
	modal.Resize(fyne.NewSize(380, 300))
	modal.Show()
}

func showAbout(window fyne.Window, language launcherLanguage) {
	text := language.text
	var modal *widget.PopUp
	closeButton := widget.NewButton(text("Close", "Cerrar"), func() { modal.Hide() })
	heading := container.NewBorder(nil, nil, nil, closeButton, launcherHeading(text("About", "Acerca de"), 28))

	author := container.NewVBox(
		launcherHeading(text("Who are you?", "¿Quién eres?"), 24),
		container.NewGridWrap(fyne.NewSize(200, 118), launcherImage("about-fox.png")),
		launcherLink("@KristanLaimon", "https://github.com/KristanLaimon"),
		launcherParagraph(text("Hi, I'm @KristanLaimon on GitHub, the developer of this port and translation. You can add me in-game as KL Sr.Krz. I'm an old GC of this game.",
			"Hola, soy el desarrollador de este port y traducción. Puedes agregarme en el juego como KL Sr.Krz. Hace tiempo llegué a GC.")),
		launcherParagraph(text("If you're interested in joining my clan, you can start the recruitment process through our page. Or not…",
			"Si te interesa unirte a mi clan, puedes iniciar el reclutamiento desde nuestra página. O no…")),
		launcherLink("KL | Kings of Logic", "https://www.kingsoflogic.site/es"),
	)
	why := container.NewVBox(
		launcherHeading(text("Why?", "¿Por qué?"), 24),
		container.NewGridWrap(fyne.NewSize(200, 118), launcherImage("about-platforms.png")),
		launcherParagraph(text("I'm actually a day-one player of this game. I love this game, it's unique in its own way, but it's only available on mobile.",
			"Juego desde el primer día. Me encanta lo que hace único a este juego y quería jugarlo en PC.")),
		launcherParagraph(text("The whole RLSS community has waited for YEARS for this game to update and have better features, but the Psyonix team is letting this game die slowly... (I want to suppose it's for reasons we don't understand).",
			"Toda la comunidad de RLSS lleva años esperando actualizaciones y mejoras. Cuesta ver cómo el juego pierde fuerza mientras seguimos esperando.")),
	)
	psyonix := container.NewVBox(
		launcherHeading("Psyonix…", 24),
		launcherParagraph(text("This port is a love letter to this game, for all the players who deserve a proper port. I DON'T PLAN TO EARN MONEY WITH THIS, it goes against Psyonix T&C. If you're a Psyonix team dev and want to contact me about this port, you can reach me on Discord at @chrislaimon.",
			"Este port es una carta de amor al juego y a los jugadores que merecen una buena versión para PC. No planeo ganar dinero con él. Si trabajas en Psyonix y quieres hablar sobre el port, escríbeme en Discord a @chrislaimon.")),
		launcherParagraph(text("I hope this reaches the RLSS team and helps improve the game for everyone. Thank you for downloading and playing RLSS Desktop!",
			"Espero que esto llegue al equipo de RLSS y ayude a mejorar el juego para todos. ¡Gracias por descargar y jugar RLSS Desktop!")),
	)
	columns := container.NewGridWithColumns(3, container.NewPadded(author), container.NewPadded(why), container.NewPadded(psyonix))
	download := container.NewVBox(
		widget.NewSeparator(),
		launcherHeading(text("BE CAREFUL", "TEN CUIDADO"), 20),
		launcherParagraph(text("Download RLSS Desktop from the official repository. Downloads from other sources may contain malware.",
			"Descarga RLSS Desktop desde el repositorio oficial. Las descargas de otros sitios pueden contener malware.")),
		launcherLink(officialDownloadURL, officialDownloadURL),
	)
	body := container.NewVScroll(columns)
	modal = widget.NewModalPopUp(container.NewPadded(container.NewBorder(heading, download, nil, nil, body)), window.Canvas())
	size := window.Canvas().Size()
	modal.Resize(fyne.NewSize(.85*size.Width, .93*size.Height))
	modal.Show()
}

func launcherAsset(name string) fyne.Resource {
	data, _ := assets.Files.ReadFile(name)
	return fyne.NewStaticResource(name, data)
}

func launcherImage(name string) *canvas.Image {
	image := canvas.NewImageFromResource(launcherAsset(name))
	image.FillMode = canvas.ImageFillContain
	return image
}

func launcherHeading(text string, size float32) *canvas.Text {
	heading := canvas.NewText(text, color.White)
	heading.TextStyle.Bold = true
	heading.TextSize = size
	return heading
}

func launcherParagraph(text string) *widget.Label {
	label := widget.NewLabelWithStyle(text, fyne.TextAlignLeading, fyne.TextStyle{Bold: true})
	label.Wrapping = fyne.TextWrapWord
	return label
}

func launcherLink(text, address string) *widget.Hyperlink {
	target, _ := url.Parse(address)
	link := widget.NewHyperlink(text, target)
	link.TextStyle.Bold = true
	return link
}

const (
	disconnectedControllerArtwork      = "disconnected-controller.png"
	disconnectedControllerTranslucency = .15
)

func controllerArtwork(name string) string {
	name = strings.ToLower(strings.TrimSpace(name))
	switch {
	case strings.Contains(name, "playstation"), strings.Contains(name, "dualshock"),
		strings.Contains(name, "dualsense"), strings.HasPrefix(name, "ps3 "),
		strings.HasPrefix(name, "ps4 "), strings.HasPrefix(name, "ps5 "):
		return "playstation-controller.png"
	case name == "":
		return disconnectedControllerArtwork
	case strings.Contains(name, "xbox"), strings.HasPrefix(name, "x360 "):
		return "xbox-controller.png"
	default:
		return "generic-controller.png"
	}
}
