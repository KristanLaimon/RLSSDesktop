package main

import (
	"image"
	"image/color"
	"net/url"
	"strings"
	"sync"
	"time"

	"fyne.io/fyne/v2"
	"fyne.io/fyne/v2/canvas"
	"fyne.io/fyne/v2/container"
	"fyne.io/fyne/v2/dialog"
	"fyne.io/fyne/v2/layout"
	"fyne.io/fyne/v2/theme"
	"fyne.io/fyne/v2/widget"
	"golang.org/x/image/font"
	"golang.org/x/image/font/opentype"
	"golang.org/x/image/math/fixed"

	"rlsideswipe/assets"
)

// build.ps1 sets the launcher version at link time.
var launcherVersion = "dev"

const aboutWarningColor fyne.ThemeColorName = "aboutWarning"

var (
	menuBlue    = color.NRGBA{R: 42, G: 53, B: 88, A: 255}
	panelBlack  = color.NRGBA{R: 10, G: 10, B: 10, A: 255}
	linkBlue    = color.NRGBA{R: 26, G: 168, B: 255, A: 255}
	creditsBlue = color.NRGBA{R: 0, G: 109, B: 239, A: 237}
	creditsGold = color.NRGBA{R: 212, G: 181, B: 0, A: 237}
	rajdhani    = launcherAsset("Rajdhani-Bold.ttf")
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
	case aboutWarningColor:
		return color.NRGBA{R: 255, G: 0, B: 148, A: 255}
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

func mainMenu(setup, options, play, update, versions, credits, about fyne.CanvasObject) fyne.CanvasObject {
	background := launcherImage("arena.png")
	background.FillMode = canvas.ImageFillStretch
	version := launcherParagraph(launcherVersion)
	version.Wrapping = fyne.TextWrapBreak
	return launcherScreen(fyne.NewSize(860, 520),
		launcherPlacement{background, 0, 0, 1, 1},
		launcherPlacement{launcherImage("desktop-logo.png"), .023, .075, .382, .326},
		launcherPlacement{setup, .45, .035, .53, .15},
		launcherPlacement{container.NewVScroll(options), .45, .19, .53, .61},
		launcherPlacement{launcherTextSize(play, 23), .438, .893, .137, .072},
		launcherPlacement{update, .023, .823, .112, .064},
		launcherPlacement{versions, .147, .823, .193, .064},
		launcherPlacement{credits, .77, .901, .098, .064},
		launcherPlacement{about, .882, .901, .098, .064},
		launcherPlacement{version, .018, .91, .40, .085},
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
	closeAction := container.NewGridWrap(fyne.NewSize(132, 43), launcherTextSize(closeButton, 24))
	heading := container.New(layout.NewCustomPaddedLayout(8, 0, 24, 14),
		container.NewBorder(nil, nil, nil, closeAction, launcherHeading(text("About", "Acerca de"), 27)))

	author := container.NewVBox(
		centeredLauncherHeading(text("Who are you?", "¿Quién eres?"), 27),
		container.NewCenter(container.NewGridWrap(fyne.NewSize(138, 131), launcherAboutPortrait(language))),
		launcherRichText(
			inlineLauncherText(text("Hi, I'm ", "Hola, soy ")),
			inlineLauncherAccent("@KristanLaimon", theme.ColorNameHyperlink),
			inlineLauncherText(text(" in GH,\nthe developer of this port/\ntranslation.", " en GitHub, el desarrollador de este port y traducción.")),
		),
		launcherParagraph(text("You can add me in-game as:  \"KL Sr.Krz\". I'm an old GC of this game.",
			"Puedes agregarme en el juego como KL Sr.Krz. Hace tiempo llegué a GC.")),
		launcherRichText(
			inlineLauncherText(text("If you're interested in joining my ", "Si te interesa unirte a mi ")),
			inlineLauncherAccent("clan (KL | Kings of Logic)", theme.ColorNameHyperlink),
			inlineLauncherText(text(" you can start recruitment process through our page. Or not...",
				" puedes iniciar el reclutamiento desde nuestra página. O no...")),
		),
	)
	why := container.NewVBox(
		centeredLauncherHeading(text("Why?", "¿Por qué?"), 27),
		container.NewCenter(container.NewGridWrap(fyne.NewSize(156, 102), launcherImage("about-platforms.png"))),
		launcherParagraph(text("I'm actually a day 1 player of this game, I love this game, it's unique in its own way, but its only restricted to mobile versions.",
			"Juego desde el primer día. Me encanta lo que hace único a este juego y quería jugarlo en PC.")),
		launcherParagraph(text("The whole RLSS community has waited for YEARS, for this game to update, have better features, but psyonix team is letting this game die slowly..... (I want to suppose its for reasons we don't understand)",
			"Toda la comunidad de RLSS lleva años esperando actualizaciones y mejoras. Cuesta ver cómo el juego pierde fuerza mientras seguimos esperando.")),
	)
	psyonix := container.NewVBox(
		centeredLauncherHeading("Psyonix...", 27),
		launcherRichText(
			inlineLauncherText(text("This port is a love letter to this game, for all the players who deserve a proper port. I DON'T PLAN TO EARN MONEY WITH THIS, it goes against psyonix T&C. If you're from a psyonix team dev, and want to contact me for any reason related to this port, you can do it through my discord: ",
				"Este port es una carta de amor al juego y a los jugadores que merecen una buena versión para PC. No planeo ganar dinero con él. Si trabajas en Psyonix y quieres hablar sobre el port, escríbeme en Discord a ")),
			inlineLauncherAccent("@chrislaimon", theme.ColorNameHyperlink),
		),
		container.New(layout.NewCustomPaddedLayout(10, 0, 0, 0), launcherParagraph(text(
			"I hope this makes a call for RLSS team and improves the game for all the gamers out there. Thank you for downloading and playing RLSS Desktop!",
			"Espero que esto llegue al equipo de RLSS y ayude a mejorar el juego para todos. ¡Gracias por descargar y jugar RLSS Desktop!"))),
	)
	columns := container.NewGridWithColumns(3,
		container.New(layout.NewCustomPaddedLayout(10, 0, 14, 14), author),
		container.New(layout.NewCustomPaddedLayout(0, 0, 14, 14), why),
		container.New(layout.NewCustomPaddedLayout(27, 0, 14, 14), psyonix),
	)
	warning := launcherRichText(
		inlineLauncherText(text("Make sure you downloaded this from: "+officialDownloadURL+", it's the ",
			"Asegúrate de haber descargado esto desde: "+officialDownloadURL+", es el ")),
		inlineLauncherAccent(text("only official download site", "único sitio oficial de descarga"), aboutWarningColor),
		inlineLauncherText(text(". If you paid for this, you were scammed, if you downloaded somewhere else its probably infected with malware, ONLY DOWNLOAD FROM GITHUB REPO. Thank you.",
			". Si pagaste por esto, te estafaron; si lo descargaste de otro sitio, probablemente esté infectado con malware. DESCARGA SOLO DEL REPOSITORIO DE GITHUB. Gracias.")),
	)
	footer := container.NewVBox(
		container.NewBorder(nil, nil, launcherHeading(text("BE CAREFUL:", "TEN CUIDADO:"), 24), nil, launcherCredits(language)),
		container.NewThemeOverride(warning, launcherSizedTheme{
			Theme: fyne.CurrentApp().Settings().Theme(), textSize: 11, innerPadding: 0,
		}),
	)
	body := container.NewVScroll(container.New(layout.NewCustomPaddedLayout(0, 0, 15, 15), columns))
	compactBody := container.NewThemeOverride(body, launcherSizedTheme{
		Theme: fyne.CurrentApp().Settings().Theme(), textSize: 15.5, innerPadding: 2,
	})
	modal = widget.NewModalPopUp(container.NewPadded(container.NewBorder(heading, footer, nil, nil, compactBody)), window.Canvas())
	size := window.Canvas().Size()
	modal.Resize(fyne.NewSize(.85*size.Width, .93*size.Height))
	modal.Show()
}

func showCredits(window fyne.Window, language launcherLanguage) {
	text := language.text
	var modal *widget.PopUp
	closeButton := widget.NewButton(text("Close", "Cerrar"), func() { modal.Hide() })
	closeAction := container.NewGridWrap(fyne.NewSize(132, 43), launcherTextSize(closeButton, 24))
	heading := container.New(layout.NewCustomPaddedLayout(8, 0, 24, 14),
		container.NewBorder(nil, nil, nil, closeAction, launcherHeading(text("Credits", "Créditos"), 27)))

	logo := container.NewCenter(container.NewGridWrap(fyne.NewSize(238, 127), launcherImage("desktop-logo.png")))
	thanks := container.NewCenter(launcherHeading(text(
		"Thanks to all the following people for helping me in the creation of this port:",
		"Gracias a todas las siguientes personas por ayudarme en la creación de este port:"), 16))
	creditName := func(value string, fill color.Color) fyne.CanvasObject {
		name := canvas.NewText(value, fill)
		name.TextStyle.Bold = true
		name.TextSize = 24
		return container.New(layout.NewCustomPaddedLayout(8, 0, 0, 0), name)
	}
	betaTesters := container.NewVBox(
		launcherHeading(text("(Beta Testers)", "(Probadores Beta)"), 21),
		container.New(layout.NewCustomPaddedLayout(0, 0, 14, 0), creditName("ZER0NINE", creditsBlue)),
		container.New(layout.NewCustomPaddedLayout(0, 0, 36, 0), creditName("Zeda", creditsBlue)),
	)
	donations := container.NewVBox(
		launcherHeading(text("Donations/Support", "Donaciones/Apoyo"), 21),
		container.New(layout.NewCustomPaddedLayout(0, 0, 43, 0), creditName("KL Zao", creditsGold)),
	)
	columns := container.NewHBox(
		container.New(layout.NewCustomPaddedLayout(0, 0, 60, 0), container.NewGridWrap(fyne.NewSize(240, 120), betaTesters)),
		donations,
	)
	footer := container.New(layout.NewCustomPaddedLayout(0, 8, 15, 15),
		container.NewCenter(launcherHeading(text(
			"And the rest of the RLSS community that found potential in this project.",
			"Y al resto de la comunidad de RLSS que vio potencial en este proyecto."), 16)))
	body := container.NewVBox(
		logo,
		container.New(layout.NewCustomPaddedLayout(10, 0, 15, 15), thanks),
		container.New(layout.NewCustomPaddedLayout(8, 0, 15, 15), columns),
	)
	modal = widget.NewModalPopUp(container.NewPadded(container.NewBorder(heading, footer, nil, nil, body)), window.Canvas())
	size := window.Canvas().Size()
	modal.Resize(fyne.NewSize(.85*size.Width, .93*size.Height))
	modal.Show()
}

func launcherAboutPortrait(language launcherLanguage) fyne.CanvasObject {
	caption := rotatedLauncherLabel(language.text("This is me, my OC", "Este soy yo, mi OC"), 9.5)
	return launcherScreen(fyne.NewSize(138, 131),
		launcherPlacement{launcherImage("about-fox.png"), 0, 0, 1, 1},
		launcherPlacement{caption, -.031, .318, .087, .506},
	)
}

var (
	launcherFontOnce sync.Once
	launcherFont     *opentype.Font
)

func rotatedLauncherLabel(value string, size float32) fyne.CanvasObject {
	launcherFontOnce.Do(func() {
		data, _ := assets.Files.ReadFile("Rajdhani-Bold.ttf")
		launcherFont, _ = opentype.Parse(data)
	})
	if launcherFont == nil {
		return launcherHeading(value, size)
	}
	const supersample = 3
	face, err := opentype.NewFace(launcherFont, &opentype.FaceOptions{
		Size: float64(size * supersample), DPI: 72, Hinting: font.HintingFull,
	})
	if err != nil {
		return launcherHeading(value, size)
	}
	metrics := face.Metrics()
	width := int((font.MeasureString(face, value) + 63) >> 6)
	height := int((metrics.Ascent + metrics.Descent + 63) >> 6)
	upright := image.NewRGBA(image.Rect(0, 0, width+2, height+2))
	drawer := &font.Drawer{
		Dst: upright, Src: image.NewUniform(color.White), Face: face,
		Dot: fixed.P(1, 1+int(metrics.Ascent>>6)),
	}
	drawer.DrawString(value)
	rotated := image.NewRGBA(image.Rect(0, 0, upright.Bounds().Dy(), upright.Bounds().Dx()))
	for y := range upright.Bounds().Dy() {
		for x := range upright.Bounds().Dx() {
			rotated.SetRGBA(y, upright.Bounds().Dx()-1-x, upright.RGBAAt(x, y))
		}
	}
	label := canvas.NewImageFromImage(rotated)
	label.FillMode = canvas.ImageFillContain
	return label
}

func launcherCredits(language launcherLanguage) fyne.CanvasObject {
	text := language.text
	author := launcherRichText(
		inlineLauncherText(text("Port/Translation made by ", "Port y traducción por ")),
		inlineLauncherAccent("@KristanLaimon", theme.ColorNameHyperlink),
		inlineLauncherText(text(" (a.k.a ", " (")),
		inlineLauncherAccent("KL Sr.Krz", theme.ColorNameError),
		inlineLauncherText(text(" in-game)", " en el juego)")),
	)
	author.Wrapping = fyne.TextWrapOff
	engine := launcherRichText(
		inlineLauncherText(text("Based on previous work (Lunaria; Translation layer) by ", "Basado en el trabajo de Lunaria (capa de traducción) de ")),
		inlineLauncherAccent("@yui0", theme.ColorNameHyperlink),
	)
	engine.Wrapping = fyne.TextWrapOff
	return container.NewThemeOverride(container.NewVBox(
		container.NewHBox(layout.NewSpacer(), author),
		container.NewHBox(layout.NewSpacer(), engine),
	), launcherSizedTheme{
		Theme: fyne.CurrentApp().Settings().Theme(), textSize: 14, innerPadding: 0,
	})
}

func launcherRichText(segments ...widget.RichTextSegment) *widget.RichText {
	rich := widget.NewRichText(segments...)
	rich.Wrapping = fyne.TextWrapWord
	return rich
}

func inlineLauncherText(text string) *widget.TextSegment {
	return &widget.TextSegment{Text: text, Style: widget.RichTextStyle{Inline: true, TextStyle: fyne.TextStyle{Bold: true}}}
}

func inlineLauncherAccent(text string, colorName fyne.ThemeColorName) *widget.TextSegment {
	return &widget.TextSegment{Text: text, Style: widget.RichTextStyle{Inline: true, ColorName: colorName, TextStyle: fyne.TextStyle{Bold: true}}}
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
	if name == theme.SizeNameInnerPadding && t.innerPadding >= 0 {
		return t.innerPadding
	}
	return t.Theme.Size(name)
}

func launcherTextSize(object fyne.CanvasObject, size float32) fyne.CanvasObject {
	return container.NewThemeOverride(object, launcherSizedTheme{Theme: fyne.CurrentApp().Settings().Theme(), textSize: size, innerPadding: -1})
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
