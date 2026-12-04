# Нетослово

**Нетослово** — игра, в которой нужно угадать слово по смысловой близости. Для догадки из словаря игра показывает её место в заранее рассчитанном списке. Чем меньше число, тем ближе догадка к загаданному слову. Можно отгадывать общее для всех слово дня или играть со случайным словом выбранной сложности.

## Устройство проекта

- [`src/api`](src/api) — модульный монолит на .NET 10. Приложение `WordoGuessr.WebAPI` запускает модули Auth, Game, Words, Email и Sagas. Общие библиотеки находятся в [`src/api/Common`](src/api/Common).
- [`src/ui`](src/ui) — фронтенд на Vue 3, TypeScript, Vite и PrimeVue.
- [`tests`](tests) — тесты Auth, Email и Game на xUnit v3. Интеграционные тесты поднимают PostgreSQL через Testcontainers.
- [`deployment`](deployment) — конфигурация Docker Compose, демонстрационные данные и дашборды Grafana.

PostgreSQL хранит данные приложения, ключи ASP.NET Core Data Protection и сообщения Wolverine. Для распределённого кеша используется Redis-совместимое хранилище, в локальном стеке это Valkey. Файлы словаря и фильтра имён загружаются из S3-совместимого хранилища. OpenTelemetry передаёт метрики в VictoriaMetrics и логи в VictoriaLogs через коллектор.

## Разработка

Запускайте команды `just` из корня репозитория. Нужен `just` версии 1.56.0 или новее в `PATH`. Список команд выводит `just`, их определения находятся в [`justfile`](justfile).

### Локальный запуск в Docker

1. Запустите Docker с поддержкой `docker compose` и скопируйте [`deployment/docker/.env.example`](deployment/docker/.env.example) в `deployment/docker/.env`.
2. Заполните параметры в `.env`.

   | Переменная | Значение |
   | --- | --- |
   | `USER_SECRETS_PATH` | Абсолютный путь к локальному каталогу, который монтируется в контейнер API. Для запуска с настройками из Compose подойдёт пустой каталог. |
   | `DATA_PROTECTION_KEY_PATH`, `DATA_PROTECTION_KEY_PASSWORD` | Абсолютный путь к файлу PKCS#12 (`.pfx`) с закрытым ключом и пароль от него. Файл должен быть доступен для чтения пользователю API в контейнере. |
   | `TLS_CERT_PATH`, `TLS_KEY_PATH` | Абсолютные пути к сертификату для `wordoguessr.localhost` и его закрытому ключу в PEM. Добавьте сертификат или выпустивший его локальный УЦ в доверенные. |
   | `MINIO_INIT_PATH` | Для демонстрационных данных укажите `../sample-data` относительно `deployment/docker` или удалите строку, чтобы Compose использовал этот путь по умолчанию. |

   Если установлен .NET SDK, файл для Data Protection можно создать командой `dotnet dev-certs https --export-path /путь/к/dataprotection-dev.pfx --password "<пароль>"`. Для выпуска локального TLS-сертификата можно использовать OpenSSL.

   ```sh
   openssl req -x509 -newkey rsa:2048 -nodes -days 365 \
     -subj "/CN=wordoguessr.localhost" -addext "subjectAltName=DNS:wordoguessr.localhost" \
     -out wordoguessr.localhost.crt -keyout wordoguessr.localhost.key
   ```

3. Выполните `just up`. Compose соберёт образы API и UI, применит миграции и загрузит файлы из каталога с демонстрационными данными в локальное S3-хранилище. Откройте [`https://wordoguessr.localhost`](https://wordoguessr.localhost).

Чтобы сыграть на новой базе, войдите как `admin@admin.local` и возьмите одноразовый код в [Mailpit](http://localhost:18025). В админке в разделе **Словарь → Загрузка слов** запустите загрузку версии `1` и дождитесь её завершения. После импорта можно создать игру со случайным словом. Для слова дня назначьте слово на нужную дату в разделе **Слова дня → Расписание**.

`just down` останавливает стек и сохраняет тома. `just down-with-data` также удаляет тома с данными. Пароли и ключ хеширования одноразовых кодов из настроек предназначены для локальной разработки.

### Сборка и проверки

Для локальной сборки решения нужен **.NET 10 SDK**. Для фронтенда используйте **Node.js 24** и pnpm версии из [`src/ui/package.json`](src/ui/package.json). При использовании Corepack выполните `corepack enable`. Установите зависимости фронтенда командой `just install-ui`.

- `just build-backend` собирает решение .NET. `just build-ui` запускает ESLint, проверяет типы TypeScript и собирает фронтенд. `just build` выполняет обе сборки.
- `just test` запускает тесты .NET. Для интеграционных тестов нужен запущенный Docker.
- `just check` проверяет и собирает фронтенд, затем запускает тесты .NET.
- `just dev-ui` запускает Vite. Для работы UI с локальным API используйте профиль отладки с прокси.

### Отладка в VS Code

Откройте корень репозитория в VS Code с расширением C# и запустите Docker. Подготовьте `deployment/docker/.env` по инструкции выше. Если полный стек уже запущен, остановите его через `just down`, чтобы освободить порты общих сервисов. Для профилей с UI выполните `just install-ui`.

Профили запускают API на хосте. Для обычного запуска API задайте путь к `.pfx` и пароль через User Secrets проекта `WordoGuessr.WebAPI`. Подставьте значения из `DATA_PROTECTION_KEY_PATH` и `DATA_PROTECTION_KEY_PASSWORD`.

```sh
dotnet user-secrets set --project src/api/WordoGuessr.WebAPI "DataProtection:CertificatePath" "<абсолютный путь к .pfx>"
dotnet user-secrets set --project src/api/WordoGuessr.WebAPI "DataProtection:CertificatePassword" "<пароль от .pfx>"
```

Выберите профиль в **Run and Debug** и нажмите F5. Задачи VS Code собирают API, запускают зависимости через Docker Compose и останавливают их после отладки.

- `Debug API` запускает API и открывает [Scalar](http://localhost:5292/scalar).
- `Debug API (migration mode)` применяет миграции и завершает процесс.
- `Debug API + UI + proxy (host_mode)` запускает Vite и Caddy и открывает [`https://wordoguessr.localhost`](https://wordoguessr.localhost).
- `Debug API + UI + proxy (cloudpub)` запускает Vite, Caddy и CloudPub. Открывает [`http://localhost:8089`](http://localhost:8089) и публикует прокси через CloudPub с Basic Auth. Задайте `CLOUDPUB_TOKEN` в `deployment/docker/.env`.

Для обоих профилей с прокси Docker должен поддерживать сеть хоста (`network_mode: host`). Caddy обращается к API на порту `5292` и к Vite на `5173`. У `host_mode` Caddy использует порты `80` и `443`, у `cloudpub` — `8089`.

## CI и публикация образов

Для pull request GitHub Actions отдельно проверяет [бэкенд](.github/workflows/backend.yml) и [фронтенд](.github/workflows/frontend.yml). Бэкенд собирается и тестируется, фронтенд проходит ESLint, проверку типов и сборку. Обе проверки собирают соответствующие Docker-образы.

При обновлении `main` или ручном запуске на этой ветке [workflow публикации](.github/workflows/publish.yml) собирает `ghcr.io/netoslovo/netoslovo-api` и `ghcr.io/netoslovo/netoslovo-ui`. Каждый образ публикуется с тегом `sha-<SHA коммита>` после успешного сканирования Trivy на критические уязвимости.

## Лицензия

Copyright (C) 2026 Mikhail Voronin.

Кроме перечисленных ниже изображений, всё оригинальное содержимое этого
репозитория, включая исходный код, скрипты, workflow, конфигурацию,
документацию и демонстрационные данные, распространяется исключительно на условиях GNU
Affero General Public License версии 3 (`AGPL-3.0-only`). Полный текст лицензии
находится в файле [`LICENSE`](LICENSE).

Следующие изображения исключены из лицензии. Все права защищены.

- [`src/ui/public/logo.svg`](src/ui/public/logo.svg)
- [`src/ui/public/favicon.svg`](src/ui/public/favicon.svg)

Сторонние зависимости и другие сторонние материалы сохраняют собственные
лицензии.
