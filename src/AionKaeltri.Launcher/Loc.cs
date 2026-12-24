namespace AionKaeltri.Launcher;

public static class Loc
{
    public static string Language { get; set; } = "ru";

    private static readonly Dictionary<string, (string ru, string en)> D = new()
    {
        ["subtitle"] = ("ВЕРСИЯ 2.7", "VERSION 2.7"),
        ["ping_site"] = ("Сайт", "Website"), ["ping_game"] = ("Игровой сервер", "Game server"),
        ["no_link"] = ("нет связи", "no connection"), ["ms"] = ("мс", "ms"),
        ["s_net"] = ("ПРОВЕРИТЬ СВЯЗЬ", "TEST CONNECTION"),
        ["until_start"] = ("ДО СТАРТА", "STARTS IN"), ["d"] = ("дн.", "d"), ["open"] = ("Открыть", "Open"),
        ["downloaded"] = ("Загрузка завершена, клиент готов.", "Download complete, the client is ready."),
        ["hide_news"] = ("СКРЫТЬ НОВОСТИ", "HIDE NEWS"), ["show_news"] = ("НОВОСТИ", "NEWS"),
        ["s_report"] = ("СООБЩИТЬ О ПРОБЛЕМЕ", "REPORT A PROBLEM"),
        ["s_report_done"] = ("На рабочем столе создан {0}. Отправьте его в поддержку.", "{0} was created on your desktop. Send it to support."),
        ["site"] = ("САЙТ", "WEBSITE"),
        ["discord"] = ("DISCORD", "DISCORD"),
        ["news"] = ("НОВОСТИ", "NEWS"),
        ["updates"] = ("ОБНОВЛЕНИЯ", "UPDATES"),
        ["no_news"] = ("Новостей пока нет", "No news yet"),
        ["no_updates"] = ("Записей об обновлениях пока нет", "No update notes yet"),
        ["read_more"] = ("ЧИТАТЬ ДАЛЕЕ", "READ MORE"),
        ["play"] = ("ИГРАТЬ", "PLAY"),
        ["playing"] = ("ИГРА ЗАПУЩЕНА", "GAME RUNNING"),
        ["update"] = ("ОБНОВИТЬ", "UPDATE"),
        ["settings"] = ("НАСТРОЙКИ", "SETTINGS"),
        ["install"] = ("УСТАНОВИТЬ", "INSTALL"),
        ["cancel"] = ("ОТМЕНА", "CANCEL"),
        ["browse"] = ("ОБЗОР", "BROWSE"),
        ["install_dir"] = ("Папка установки", "Install folder"),
        ["choose_folder"] = ("Выберите папку и нажмите «Установить»", "Choose a folder and press Install"),
        ["pick_folder"] = ("Выберите папку для установки игры", "Choose the game install folder"),
        ["connecting"] = ("Подключение к серверу…", "Connecting to server…"),
        ["checking"] = ("Проверка обновлений…", "Checking for updates…"),
        ["scanning"] = ("Проверка файлов", "Verifying files"),
        ["downloading"] = ("Загрузка", "Downloading"),
        ["unpacking"] = ("Распаковка", "Unpacking"),
        ["verifying"] = ("Проверка целостности", "Verifying integrity"),
        ["installing_comp"] = ("Установка компонентов DirectX…", "Installing DirectX components…"),
        ["finishing"] = ("Завершение установки…", "Finishing installation…"),
        ["up_to_date"] = ("Клиент актуален. Приятной игры!", "Client is up to date. Enjoy the game!"),
        ["update_found"] = ("Доступно обновление: файлов — {0}, {1}", "Update available: {0} files, {1}"),
        ["offline"] = ("Нет связи с сервером. Работа по сохранённым данным.", "Server unreachable. Using saved data."),
        ["cancelled"] = ("Прервано. Загрузка продолжится с того же места.", "Cancelled. Download will resume where it stopped."),
        ["error"] = ("Ошибка", "Error"),
        ["done_install"] = ("Установка завершена", "Installation complete"),
        ["files_of"] = ("файл {0} из {1}", "file {0} of {1}"),
        ["left"] = ("осталось {0}", "{0} left"),
        ["running_game"] = ("Игра уже запущена.", "The game is already running."),
        ["need_dir"] = ("Укажите папку установки.", "Please specify an install folder."),
        ["dir_not_writable"] = ("Не удаётся записать в эту папку. Выберите другую (например, на диске D:).", "Cannot write to this folder. Choose another one."),
        ["dir_not_empty"] = ("Папка не пуста. Клиент рекомендуется ставить в чистую папку. Продолжить установку сюда?", "The folder is not empty. A clean folder is recommended. Install here anyway?"),
        ["yes"] = ("ДА", "YES"), ["no"] = ("НЕТ", "NO"), ["ok"] = ("ОК", "OK"), ["close"] = ("ЗАКРЫТЬ", "CLOSE"),
        ["mandatory_offline"] = ("Для запуска требуется обязательное обновление, а сервер недоступен.", "A mandatory update is required but the server is unreachable."),
        ["dx_missing"] = ("Для игры нужен DirectX End-User Runtime (d3dx9_38.dll). Установите его с сайта Microsoft и повторите запуск.", "The game requires the DirectX End-User Runtime (d3dx9_38.dll). Install it from Microsoft and try again."),
        ["launcher_update"] = ("Обновление лаунчера…", "Updating launcher…"),
        ["s_title"] = ("НАСТРОЙКИ", "SETTINGS"),
        ["s_folder"] = ("Папка игры", "Game folder"),
        ["s_change"] = ("ИЗМЕНИТЬ", "CHANGE"),
        ["s_language"] = ("Язык лаунчера", "Launcher language"),
        ["s_auto"] = ("Автоматические обновления", "Automatic updates"),
        ["s_auto_hint"] = ("Если выключено, обновления ставятся только по кнопке «Обновить» (кроме обязательных).", "When off, updates install only via the Update button (except mandatory ones)."),
        ["s_speed"] = ("Ограничение скорости загрузки (МБ/с, 0 — без ограничения)", "Download speed limit (MB/s, 0 = unlimited)"),
        ["s_verify"] = ("ПРОВЕРИТЬ ЦЕЛОСТНОСТЬ", "VERIFY INTEGRITY"),
        ["s_clean"] = ("ОЧИСТИТЬ ВРЕМЕННЫЕ ФАЙЛЫ", "CLEAN TEMP FILES"),
        ["s_open"] = ("ОТКРЫТЬ ПАПКУ ИГРЫ", "OPEN GAME FOLDER"),
        ["s_cleaned"] = ("Освобождено: {0}", "Freed: {0}"),
        ["s_move_q"] = ("Переместить уже установленные файлы в новую папку?\n\nДА — файлы будут перенесены.\nНЕТ — лаунчер просто начнёт использовать новую папку (клиент будет скачан заново).", "Move the installed files to the new folder?\n\nYES — files will be moved.\nNO — the launcher will just use the new folder (the client will be downloaded again)."),
        ["s_moving"] = ("Перенос файлов…", "Moving files…"),
        ["s_busy"] = ("Дождитесь окончания загрузки или отмените её.", "Wait for the download to finish or cancel it."),
        ["unit_b"] = ("Б", "B"), ["unit_kb"] = ("КБ", "KB"), ["unit_mb"] = ("МБ", "MB"), ["unit_gb"] = ("ГБ", "GB"),
        ["per_s"] = ("/с", "/s"), ["h"] = ("ч", "h"), ["m"] = ("мин", "min"), ["s"] = ("с", "s"),
    };

    public static string T(string key) => D.TryGetValue(key, out var v) ? (Language == "en" ? v.en : v.ru) : key;
    public static string T(string key, params object[] a) => string.Format(T(key), a);

    public static string Bytes(double b)
    {
        string[] u = { "unit_b", "unit_kb", "unit_mb", "unit_gb" };
        var i = 0;
        while (b >= 1024 && i < u.Length - 1) { b /= 1024; i++; }
        return (i == 0 ? $"{b:F0}" : i == 3 ? $"{b:F2}" : $"{b:F1}") + " " + T(u[i]);
    }

    public static string Eta(TimeSpan t)
    {
        if (t.TotalHours >= 1) return $"{(int)t.TotalHours} {T("h")} {t.Minutes} {T("m")}";
        if (t.TotalMinutes >= 1) return $"{t.Minutes} {T("m")} {t.Seconds} {T("s")}";
        return $"{Math.Max(1, t.Seconds)} {T("s")}";
    }
}
