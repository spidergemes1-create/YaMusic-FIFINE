# Я.Музыка для FIFINE

Управление настольной Яндекс Музыкой с FIFINE AmpliGame D6 на Windows.

![Классический и стеклянный дизайн кнопок «Я.Музыка»](images/preview.png)

## Установка

1. Скачай файл **com.spidergames.yandexmusic.sdPlugin** в [Releases](https://github.com/spidergemes1-create/YaMusic-FIFINE/releases/latest).
2. Открой файл через FIFINE Control Deck. Если ассоциации с `.sdPlugin` нет, распакуй пакет как ZIP и скопируй вложенную папку `com.spidergames.yandexmusic.sdPlugin` в `%APPDATA%\HotSpot\StreamDock\plugins`. Затем полностью перезапусти Control Deck.
3. Перетащи нужные действия из категории **Я.Музыка** на кнопки. В свойствах каждой кнопки можно выбрать **Классический** стиль или **Стекло**.

Доступны предыдущий и следующий трек, воспроизведение и пауза, обложка, лайк, дизлайк и громкость Яндекс Музыки в микшере Windows. Лайк и дизлайк кратковременно активируют окно плеера, чтобы отправить сочетания F и D. Полноэкранная игра может помешать переключению окна.

## Сборка

Windows x64, .NET Framework 4.x и Python 3. Запусти `./build.ps1` из PowerShell. Затем запусти `python package.py`. Пакет появится в папке `dist`.

Я.Музыка — независимый плагин Spider Games. Для сообщений об ошибках используй раздел Issues.
