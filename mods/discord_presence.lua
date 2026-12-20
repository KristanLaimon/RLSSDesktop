local application_id = "1584075846807724199"

sideswipe.on("match.state", function(match)
    if match.state == "in_match" then
        local details = "En partida · " .. match.mode
        if match.estimatedEndTimestamp then
            sideswipe.discordPresence(application_id, details, "Tiempo estimado", match.estimatedEndTimestamp)
        else
            sideswipe.discordPresence(application_id, details)
        end
    elseif match.state == "training" then
        sideswipe.discordPresence(application_id, "En entrenamiento")
    elseif match.state == "loading" then
        sideswipe.discordPresence(application_id, "Cargando partida", match.mode)
    elseif match.state == "menu" then
        sideswipe.discordPresence(application_id, "En el menú")
    else
        sideswipe.discordPresence(application_id, "Iniciando Sideswipe")
    end
end)
