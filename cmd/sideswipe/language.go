package main

type launcherLanguage string

const (
	english launcherLanguage = "en"
	spanish launcherLanguage = "es"
)

func (language launcherLanguage) text(en, es string) string {
	if language == spanish {
		return es
	}
	return en
}

func (language launcherLanguage) gameLocale() string {
	return language.text("en-US", "es-MX")
}
