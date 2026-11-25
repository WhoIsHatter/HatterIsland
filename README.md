# HatterIsland

Плавающий виджет для Windows. Показывает время, управление музыкой, таймер и уведомления. Синхронизированный текст песни можно вывести в острове, в отдельных капсулах или в режиме «Марионетка» с анимированными щупальцами.

## Запуск

1. Распакуйте архив `HatterIsland-v1.0.0-win-x64.zip` целиком.
2. Запустите `HatterIsland.exe`. Для переносимой сборки отдельная установка .NET не нужна.
3. Щёлкните по острову правой кнопкой мыши, чтобы открыть настройки. Обычно сайт настроек доступен на [localhost:47618](http://localhost:47618/).

Сборка предназначена для 64-разрядной Windows 10 (версия 2004 или новее) и Windows 11. Отображение поверх игр зависит от оконного режима игры. Для Minecraft Java используйте полноэкранный режим без рамки.

## Сборка из исходников

Понадобится Windows и SDK .NET 8 или новее. Выполните из корня проекта:

```powershell
dotnet publish Island.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:AssemblyName=HatterIsland -p:Product=HatterIsland -p:Version=1.0.0 -o bin/publish
```

Готовый файл появится в `bin/publish/HatterIsland.exe`. Для перераспространения используйте переносимый архив с уведомлениями о сторонних компонентах.
