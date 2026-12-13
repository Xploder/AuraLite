using Windows.System.UserProfile;

namespace AuraLite;

internal enum Phrase
{
    Controller, Detect, Ready, Detecting, Detected, Unavailable, Lighting, Channel, ChooseChannel,
    Mode, Static, Cycle, Rainbow, Brightness, LedCount, Profiles, ProfileName, Save, Delete, Load,
    Autostart, Language, WindowsDefault, Settings,
    SendFailed, ConfigChanged, MissingChannel, InvalidCount, MissingName,
    Saved, Deleted, MissingPath, ErrorDetails, TrayOpen, TrayExit, RestoreLighting, LightingUpdated, StartupProfile, LastProfile, NewProfile, Cancel, UpdateProfile, ProfileActions, DuplicateProfile, ReadOnly, Mainboard,
    Changed, Reapply, Reset, Undo, Restored, Draft, Loaded,
    Off, CountHint, StartHint, RestoreHint,
    Retry, Zones, Connection, DraftReady, ApplyAll, ResumeDraft
}

internal sealed class UiLanguage
{
    public static readonly string[] Codes = ["auto", "en", "de", "es", "fr", "pt"];
    public static readonly string[] NativeNames = ["", "English", "Deutsch", "Español", "Français", "Português"];

    private static readonly string[][] Catalog =
    [
        ["Controller", "Controller", "Controlador", "Contrôleur", "Controlador"],
        ["Detect controller", "Controller prüfen", "Detectar controlador", "Détecter le contrôleur", "Detetar controlador"],
        ["Ready to read firmware and configuration.", "Bereit zur Firmware- und Konfigurationsabfrage.", "Listo para leer el firmware y la configuración.", "Prêt à lire le micrologiciel et la configuration.", "Pronto para ler o firmware e a configuração."],
        ["Reading firmware and configuration…", "Firmware und Konfiguration werden abgefragt …", "Leyendo el firmware y la configuración…", "Lecture du micrologiciel et de la configuration…", "A ler o firmware e a configuração…"],
        ["Controller detected", "Controller erkannt", "Controlador detectado", "Contrôleur détecté", "Controlador detetado"],
        ["Controller unavailable", "Controller nicht verfügbar", "Controlador no disponible", "Contrôleur indisponible", "Controlador indisponível"],
        ["Lighting", "Beleuchtung", "Iluminación", "Éclairage", "Iluminação"],
        ["Lighting zone", "Beleuchtungszone", "Zona de iluminación", "Zone lumineuse", "Zona de iluminação"],
        ["Select a channel", "Kanal auswählen", "Seleccionar canal", "Sélectionner un canal", "Selecionar canal"],
        ["Effect", "Effekt", "Efecto", "Effet", "Efeito"],
        ["Static", "Statisch", "Estático", "Fixe", "Estático"],
        ["Color cycle", "Farbzyklus", "Ciclo de colores", "Cycle de couleurs", "Ciclo de cores"],
        ["Rainbow · hardware test", "Regenbogen · Hardwaretest", "Arcoíris · prueba de hardware", "Arc-en-ciel · test matériel", "Arco-íris · teste de hardware"],
        ["Brightness (%)", "Helligkeit (%)", "Brillo (%)", "Luminosité (%)", "Brilho (%)"],
        ["LEDs in this zone", "LEDs in dieser Zone", "LED en esta zona", "LED dans cette zone", "LEDs nesta zona"],
        ["Profiles", "Profile", "Perfiles", "Profils", "Perfis"],
        ["Profile name", "Profilname", "Nombre del perfil", "Nom du profil", "Nome do perfil"],
        ["Save", "Speichern", "Guardar", "Enregistrer", "Guardar"],
        ["Delete", "Löschen", "Eliminar", "Supprimer", "Eliminar"],
        ["Load a saved profile", "Gespeichertes Profil laden", "Cargar un perfil guardado", "Charger un profil enregistré", "Carregar um perfil guardado"],
        ["Start AuraLite in the tray at Windows sign-in", "AuraLite bei der Windows-Anmeldung im Tray starten", "Iniciar AuraLite en la bandeja al iniciar sesión en Windows", "Lancer AuraLite dans la zone de notification à la connexion Windows", "Iniciar o AuraLite na área de notificação ao iniciar sessão no Windows"],
        ["Language", "Sprache", "Idioma", "Langue", "Idioma"],
        ["Windows default", "Windows-Standard", "Predeterminado de Windows", "Par défaut de Windows", "Predefinição do Windows"],
        ["Settings", "Einstellungen", "Configuración", "Paramètres", "Definições"],
        ["Transfer failed", "Übertragung fehlgeschlagen", "Error de transferencia", "Échec du transfert", "Falha na transferência"],
        ["The configuration changed. Detect the controller again.", "Die Konfiguration hat sich geändert. Controller erneut prüfen.", "La configuración ha cambiado. Detecta de nuevo el controlador.", "La configuration a changé. Détectez à nouveau le contrôleur.", "A configuração mudou. Detete novamente o controlador."],
        ["Select an available lighting zone.", "Eine verfügbare Beleuchtungszone auswählen.", "Elige una zona de iluminación disponible.", "Choisissez une zone d’éclairage disponible.", "Selecione uma zona de iluminação disponível."],
        ["Enter a whole number of LEDs.", "Die LED-Anzahl muss eine ganze Zahl sein.", "Introduce un número entero de LED.", "Saisissez un nombre entier de LED.", "Introduza um número inteiro de LED."],
        ["Enter a profile name.", "Einen Profilnamen eingeben.", "Introduce un nombre de perfil.", "Saisissez un nom de profil.", "Introduza um nome de perfil."],
        ["Profile saved", "Profil gespeichert", "Perfil guardado", "Profil enregistré", "Perfil guardado"],
        ["Profile deleted", "Profil gelöscht", "Perfil eliminado", "Profil supprimé", "Perfil eliminado"],
        ["The app path could not be found.", "Programmpfad wurde nicht gefunden.", "No se encontró la ruta de la aplicación.", "Le chemin de l’application est introuvable.", "Não foi possível localizar o caminho da aplicação."],
        ["Diagnostics", "Diagnose", "Diagnóstico", "Diagnostic", "Diagnóstico"],
        ["Open AuraLite", "AuraLite öffnen", "Abrir AuraLite", "Ouvrir AuraLite", "Abrir AuraLite"],
        ["Quit", "Beenden", "Salir", "Quitter", "Sair"],
        ["Restore lighting at launch and after sleep", "Beleuchtung beim Start und nach Standby wiederherstellen", "Restaurar iluminación al iniciar y tras la suspensión", "Rétablir l’éclairage au démarrage et après veille", "Restaurar iluminação ao iniciar e após suspensão"],
        ["Lighting updated", "Beleuchtung aktualisiert", "Iluminación actualizada", "Éclairage mis à jour", "Iluminação atualizada"],
        ["Startup profile", "Startprofil", "Perfil de inicio", "Profil au démarrage", "Perfil de arranque"],
        ["Last selected profile", "Zuletzt ausgewähltes Profil", "Último perfil seleccionado", "Dernier profil sélectionné", "Último perfil selecionado"],
        ["New", "Neu", "Nuevo", "Nouveau", "Novo"],
        ["Cancel", "Abbrechen", "Cancelar", "Annuler", "Cancelar"],
        ["Update selected profile", "Ausgewähltes Profil aktualisieren", "Actualizar perfil seleccionado", "Mettre à jour le profil sélectionné", "Atualizar perfil selecionado"],
        ["Profile actions", "Profilaktionen", "Acciones de perfil", "Actions du profil", "Ações do perfil"],
        ["A profile with that name already exists.", "Ein Profil mit diesem Namen gibt es bereits.", "Ya existe un perfil con ese nombre.", "Un profil porte déjà ce nom.", "Já existe um perfil com esse nome."],
        ["Controller detected · lighting unavailable", "Controller erkannt · Lichtsteuerung nicht verfügbar", "Controlador detectado · iluminación no disponible", "Contrôleur détecté · éclairage indisponible", "Controlador detetado · iluminação indisponível"],
        ["Mainboard lighting", "Mainboard-Beleuchtung", "Iluminación de la placa base", "Éclairage de la carte mère", "Iluminação da placa-mãe"],
        ["Unsaved zones: {0}", "Ungespeicherte Zonen: {0}", "Zonas sin guardar: {0}", "Zones non enregistrées : {0}", "Zonas não salvas: {0}"],
        ["Reapply saved profile", "Gespeichertes Profil erneut anwenden", "Volver a aplicar el perfil guardado", "Réappliquer le profil enregistré", "Reaplicar perfil salvo"],
        ["Restore saved settings", "Gespeicherte Werte wiederherstellen", "Restaurar ajustes guardados", "Rétablir les réglages enregistrés", "Restaurar ajustes salvos"],
        ["Undo", "Rückgängig", "Deshacer", "Annuler", "Desfazer"],
        ["Profile restored", "Profil wiederhergestellt", "Perfil restaurado", "Profil restauré", "Perfil restaurado"],
        ["Restore unsaved changes", "Ungespeicherte Änderungen laden", "Recuperar cambios sin guardar", "Récupérer les modifications", "Recuperar alterações não salvas"],
        ["Loaded only", "Nur geladen", "Solo cargado", "Chargé uniquement", "Apenas carregado"],
        ["Light off · 0%", "Licht aus · 0 %", "Luz apagada · 0 %", "Éclairage éteint · 0 %", "Luz apagada · 0%"],
        ["For a strip, enter the total number of LEDs.", "Bei einem Streifen die Gesamtzahl der LEDs eingeben.", "Para una tira, indica el total de LED.", "Pour un ruban, indiquez le nombre total de LED.", "Para uma fita, informe o total de LEDs."],
        ["At launch, the profile loads without changing the lights.", "Beim Start wird das Profil geladen. Das Licht bleibt unverändert.", "Al iniciar, se carga el perfil sin cambiar las luces.", "Au démarrage, le profil se charge sans modifier l’éclairage.", "Ao iniciar, o perfil é carregado sem alterar as luzes."],
        ["Launch uses the startup profile. Wake restores the last lighting.", "Beim Start gilt das Startprofil, nach Standby die letzte Beleuchtung.", "Al iniciar se aplica el perfil. Al reanudar vuelven los últimos ajustes.", "Au démarrage, le profil est appliqué. Au réveil, le dernier éclairage revient.", "Ao iniciar, o perfil é aplicado. Ao retomar, a última iluminação é restaurada."],
        ["Retry", "Erneut prüfen", "Reintentar", "Réessayer", "Tentar novamente"],
        ["Zones updated: {0}", "Aktualisierte Zonen: {0}", "Zonas actualizadas: {0}", "Zones mises à jour : {0}", "Zonas atualizadas: {0}"],
        ["Close other RGB apps and retry.", "Andere RGB-Apps schließen und erneut prüfen.", "Cierra otras apps RGB y vuelve a intentarlo.", "Fermez les autres applications RVB et réessayez.", "Feche outros aplicativos RGB e tente novamente."],
        ["Unsaved changes available", "Entwurf verfügbar", "Cambios sin guardar disponibles", "Modifications disponibles", "Alterações disponíveis"],
        ["Apply all zones", "Alle Zonen anwenden", "Aplicar a todas las zonas", "Appliquer à toutes les zones", "Aplicar a todas as zonas"],
        ["Load draft", "Entwurf laden", "Cargar borrador", "Charger le brouillon", "Carregar rascunho"]
    ];

    private readonly int column;

    public UiLanguage(string choice)
    {
        if (choice == "auto")
        {
            choice = GlobalizationPreferences.Languages
                .Select(tag => tag.Split('-', 2)[0].ToLowerInvariant())
                .FirstOrDefault(code => Array.IndexOf(Codes, code) > 0) ?? "en";
        }
        column = Math.Max(0, Array.IndexOf(Codes, choice) - 1);
    }

    public string this[Phrase phrase] => Catalog[(int)phrase][column];
}
