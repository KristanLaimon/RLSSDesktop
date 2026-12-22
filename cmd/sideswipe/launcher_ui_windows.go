package main

import (
	"image/color"
	"net/url"
	"strings"
	"time"

	"fyne.io/fyne/v2"
	"fyne.io/fyne/v2/canvas"
	"fyne.io/fyne/v2/container"
	"fyne.io/fyne/v2/dialog"
	"fyne.io/fyne/v2/layout"
	"fyne.io/fyne/v2/theme"
	"fyne.io/fyne/v2/widget"

	"rlsideswipe/assets"
)

// Build-Portable.ps1 sets the launcher version at link time.
var launcherVersion = "dev"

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
	onResize   func(fyne.Size)
}

func (l *launcherLayout) MinSize(_ []fyne.CanvasObject) fyne.Size { return l.minimum }

func (l *launcherLayout) Layout(_ []fyne.CanvasObject, size fyne.Size) {
	for _, p := range l.placements {
		p.object.Move(fyne.NewPos(p.x*size.Width, p.y*size.Height))
		p.object.Resize(fyne.NewSize(p.width*size.Width, p.height*size.Height))
	}
	if l.onResize != nil {
		l.onResize(size)
	}
}

func launcherScreen(minimum fyne.Size, placements ...launcherPlacement) *fyne.Container {
	objects := make([]fyne.CanvasObject, 0, len(placements))
	for _, p := range placements {
		objects = append(objects, p.object)
	}
	return container.New(&launcherLayout{minimum: minimum, placements: placements}, objects...)
}

func loadingScreen() (*fyne.Container, *fyne.Animation) {
	message := launcherHeading("Loading engine and dependencies…", 27)
	message.Alignment = fyne.TextAlignCenter
	track := launcherImage("loading-track.png")
	car := launcherImage("loading-car.png")
	car.Translucency = 1
	carLayer := container.NewWithoutLayout(car)
	scene := launcherScreen(fyne.NewSize(860, 520),
		launcherPlacement{canvas.NewRectangle(color.Black), 0, 0, 1, 1},
		launcherPlacement{launcherImage("desktop-logo.png"), .248, .153, .466, .384},
		launcherPlacement{track, .21, .558, .56, .193},
		launcherPlacement{carLayer, .21, .558, .56, .193},
		launcherPlacement{message, .16, .76, .64, .08},
	)
	animation := fyne.NewAnimation(2200*time.Millisecond, func(progress float32) {
		const trackAspect = 812.0 / 175.0
		size := carLayer.Size()
		width := fyne.Min(size.Width, size.Height*trackAspect)
		height := width / trackAspect
		x := .96 - .92*progress
		curve := 2*x - 1
		// Match the dashed arc and fade at its ends as the pass restarts.
		y := .55 + .41*curve*curve
		carWidth, carHeight := .21*width, .78*height
		car.Resize(fyne.NewSize(carWidth, carHeight))
		car.Move(fyne.NewPos(
			(size.Width-width)/2+x*width-carWidth/2,
			(size.Height-height)/2+y*height-.66*carHeight,
		))
		car.Translucency = 1 - float64(fyne.Min(1, 9*fyne.Min(progress, 1-progress)))
		canvas.Refresh(car)
	})
	animation.Curve = fyne.AnimationLinear
	animation.RepeatCount = fyne.AnimationRepeatForever
	return scene, animation
}

func mainMenu(setup, options, play, about, credits fyne.CanvasObject) fyne.CanvasObject {
	background := launcherImage("arena.png")
	background.FillMode = canvas.ImageFillStretch
	version := launcherParagraph(launcherVersion)
	version.Wrapping = fyne.TextWrapBreak
	return launcherScreen(fyne.NewSize(860, 520),
		launcherPlacement{background, 0, 0, 1, 1},
		launcherPlacement{launcherImage("desktop-logo.png"), .023, .075, .382, .326},
		launcherPlacement{setup, .45, .035, .53, .15},
		launcherPlacement{container.NewVScroll(options), .45, .19, .53, .61},
		launcherPlacement{launcherTextSize(play, 23), .438, .814, .137, .072},
		launcherPlacement{about, .882, .83, .098, .064},
		launcherPlacement{version, .018, .91, .40, .085},
		launcherPlacement{credits, .43, .895, .562, .096},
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
	closeAction := container.NewGridWrap(fyne.NewSize(132, 44), launcherTextSize(closeButton, 23))
	heading := container.New(layout.NewCustomPaddedLayout(12, 0, 24, 14),
		container.NewBorder(nil, nil, nil, closeAction, launcherHeading(text("About", "Acerca de"), 27)))

	author := container.NewVBox(
		centeredLauncherHeading(text("Who are you?", "¿Quién eres?"), 25),
		container.NewCenter(container.NewGridWrap(fyne.NewSize(135, 127), launcherImage("about-fox.png"))),
		launcherRichText(
			inlineLauncherText(text("Hi, I'm ", "Hola, soy ")),
			inlineLauncherLink("@KristanLaimon", "https://github.com/KristanLaimon"),
			inlineLauncherText(text(" on GitHub, the developer of this port and translation.", " en GitHub, el desarrollador de este port y traducción.")),
		),
		launcherParagraph(text("You can add me in-game as KL Sr.Krz. I'm an old GC of this game.",
			"Puedes agregarme en el juego como KL Sr.Krz. Hace tiempo llegué a GC.")),
		launcherRichText(
			inlineLauncherText(text("If you're interested in joining my clan (", "Si te interesa unirte a mi clan (")),
			inlineLauncherLink("KL | Kings of Logic", "https://www.kingsoflogic.site/es"),
			inlineLauncherText(text(") you can start the recruitment process through our page. Or not...",
				") puedes iniciar el reclutamiento desde nuestra página. O no...")),
		),
	)
	why := container.NewVBox(
		centeredLauncherHeading(text("Why?", "¿Por qué?"), 25),
		container.NewCenter(container.NewGridWrap(fyne.NewSize(144, 113), launcherImage("about-platforms.png"))),
		launcherParagraph(text("I'm actually a day-one player of this game. I love this game, it's unique in its own way, but it's only available on mobile.",
			"Juego desde el primer día. Me encanta lo que hace único a este juego y quería jugarlo en PC.")),
		launcherParagraph(text("The whole RLSS community has waited for YEARS for this game to update and have better features, but the Psyonix team is letting this game die slowly... (I want to suppose it's for reasons we don't understand).",
			"Toda la comunidad de RLSS lleva años esperando actualizaciones y mejoras. Cuesta ver cómo el juego pierde fuerza mientras seguimos esperando.")),
	)
	psyonix := container.NewVBox(
		centeredLauncherHeading("Psyonix...", 25),
		launcherRichText(
			inlineLauncherText(text("This port is a love letter to this game, for all the players who deserve a proper port. I DON'T PLAN TO EARN MONEY WITH THIS, it goes against Psyonix T&C. If you're a Psyonix team dev and want to contact me about this port, you can reach me on Discord at ",
				"Este port es una carta de amor al juego y a los jugadores que merecen una buena versión para PC. No planeo ganar dinero con él. Si trabajas en Psyonix y quieres hablar sobre el port, escríbeme en Discord a ")),
			&widget.TextSegment{Text: "@chrislaimon", Style: widget.RichTextStyle{Inline: true, ColorName: theme.ColorNameHyperlink, TextStyle: fyne.TextStyle{Bold: true}}},
		),
		launcherParagraph(text("I hope this reaches the RLSS team and helps improve the game for everyone. Thank you for downloading and playing RLSS Desktop!",
			"Espero que esto llegue al equipo de RLSS y ayude a mejorar el juego para todos. ¡Gracias por descargar y jugar RLSS Desktop!")),
	)
	columns := container.NewGridWithColumns(3,
		container.New(layout.NewCustomPaddedLayout(10, 0, 14, 14), author),
		container.New(layout.NewCustomPaddedLayout(0, 0, 14, 14), why),
		container.New(layout.NewCustomPaddedLayout(27, 0, 14, 14), psyonix),
	)
	download := launcherRichText(
		inlineLauncherText(text("Make sure you downloaded this from the official repository at ", "Descarga RLSS Desktop desde el repositorio oficial en ")),
		inlineLauncherLink(officialDownloadURL, officialDownloadURL),
		inlineLauncherText(text(". Downloads from other sources may contain malware.", ". Las descargas de otros sitios pueden contener malware.")),
	)
	footer := container.NewVBox(launcherHeading(text("BE CAREFUL", "TEN CUIDADO"), 20), launcherTextSize(download, 12))
	body := container.NewVScroll(container.New(layout.NewCustomPaddedLayout(0, 0, 15, 15), columns))
	compactBody := container.NewThemeOverride(body, launcherSizedTheme{
		Theme: fyne.CurrentApp().Settings().Theme(), textSize: 15, innerPadding: 4,
	})
	modal = widget.NewModalPopUp(container.NewPadded(container.NewBorder(heading, footer, nil, nil, compactBody)), window.Canvas())
	size := window.Canvas().Size()
	modal.Resize(fyne.NewSize(.85*size.Width, .93*size.Height))
	modal.Show()
}

func launcherCredits(language launcherLanguage) fyne.CanvasObject {
	text := language.text
	author := launcherRichText(
		inlineLauncherText(text("Port/Translation made by ", "Port y traducción por ")),
		inlineLauncherLink("@KristanLaimon", "https://github.com/KristanLaimon"),
		inlineLauncherText(text(" (a.k.a ", " (")),
		&widget.TextSegment{Text: "KL Sr.Krz", Style: widget.RichTextStyle{Inline: true, ColorName: theme.ColorNameError, TextStyle: fyne.TextStyle{Bold: true}}},
		inlineLauncherText(text(" in-game)", " en el juego)")),
	)
	engine := launcherRichText(
		inlineLauncherText(text("Based on previous work (Lunaria; Translation layer) by ", "Basado en el trabajo de Lunaria (capa de traducción) de ")),
		inlineLauncherLink("@yui0", "https://github.com/yui0/lunaria"),
	)
	bullet := func(line fyne.CanvasObject) fyne.CanvasObject {
		return container.NewBorder(nil, nil, launcherHeading("•", 14), nil, line)
	}
	rows := container.NewGridWithRows(2, bullet(author), bullet(engine))
	label := container.NewCenter(launcherHeading(text("Credits", "Créditos"), 16))
	return launcherTextSize(container.NewBorder(nil, nil, label, nil, rows), 14)
}

func launcherRichText(segments ...widget.RichTextSegment) *widget.RichText {
	rich := widget.NewRichText(segments...)
	rich.Wrapping = fyne.TextWrapWord
	return rich
}

func inlineLauncherText(text string) *widget.TextSegment {
	return &widget.TextSegment{Text: text, Style: widget.RichTextStyle{Inline: true, TextStyle: fyne.TextStyle{Bold: true}}}
}

func inlineLauncherLink(text, address string) *widget.HyperlinkSegment {
	target, _ := url.Parse(address)
	return &widget.HyperlinkSegment{Text: text, URL: target}
}

func centeredLauncherHeading(text string, size float32) *canvas.Text {
	heading := launcherHeading(text, size)
	heading.Alignment = fyne.TextAlignCenter
	return heading
}

type launcherSizedTheme struct {
	fyne.Theme
	textSize, innerPadding float32
}

func (t launcherSizedTheme) Size(name fyne.ThemeSizeName) float32 {
	if name == theme.SizeNameText {
		return t.textSize
	}
	if name == theme.SizeNameInnerPadding && t.innerPadding > 0 {
		return t.innerPadding
	}
	return t.Theme.Size(name)
}

func launcherTextSize(object fyne.CanvasObject, size float32) fyne.CanvasObject {
	return container.NewThemeOverride(object, launcherSizedTheme{Theme: fyne.CurrentApp().Settings().Theme(), textSize: size})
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
