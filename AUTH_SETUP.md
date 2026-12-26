# Configuración de inicio de sesión (Microsoft y Google)

MangaReader usa **OAuth 2.0 + PKCE** exclusivamente para **verificar tu identidad** y vincular tu perfil local.
No guarda contraseñas, no requiere `client_secret` y **no envía mangas, progreso ni estadísticas** a Microsoft ni a Google.

## Ubicación del archivo de configuración

Copiá `auth.config.example.json` a:

```text
%LOCALAPPDATA%\MangaReader\auth.config.json
```

*(Este archivo es local y nunca debe subirse a Git con credenciales reales.)*

## 1. Obtener credenciales gratuitas en Microsoft Entra ID

1. Entrá al **Microsoft Entra admin center** (sección **App registrations**).
2. Hacé clic en **New registration**.
3. Elegí un nombre (por ejemplo `MangaReader Desktop`).
4. En *Supported account types*, seleccioná **Personal Microsoft accounts only** (o cuentas personales y organizacionales).
5. En *Redirect URI*, elegí **Public client/native (mobile & desktop)** apuntando al callback loopback local `127.0.0.1` ruta `/callback/`.
6. Copiá el **Application (client) ID** (formato GUID) en `Microsoft.ClientId`.
7. En la pestaña **Endpoints**, copiá el **OAuth 2.0 authorization endpoint (v2)** en `Microsoft.AuthorizeEndpoint` y el **OAuth 2.0 token endpoint (v2)** en `Microsoft.TokenEndpoint`.

## 2. Obtener credenciales gratuitas en Google Cloud Console

1. Entrá a **Google Cloud Console** y creá un proyecto gratuito.
2. En **APIs & Services → OAuth consent screen**, configurá la pantalla de consentimiento con tipo **External** (permisos mínimos: `openid`, `email`, `profile`).
3. Mientras esté en modo de prueba (*Testing*), agregá tu correo en **Test users**.
4. En **APIs & Services → Credentials → Create Credentials → OAuth client ID**, elegí **Desktop app**.
5. Copiá el **Client ID** en `Google.ClientId`.
6. Completá `Google.AuthorizeEndpoint` y `Google.TokenEndpoint` con los endpoints oficiales de autorización y token OAuth 2.0 que figuran en el JSON descargado de tu cliente en Google Cloud Console.

## Seguridad y almacenamiento local

- **Tokens OAuth:** se almacenan cifrados por usuario de Windows usando **Windows DPAPI** (`%LOCALAPPDATA%\MangaReader\auth\`).
- **Bases de datos SQLite:** se separan físicamente por perfil (`profiles\guest\mangareader.db` y `profiles\{id}\mangareader.db`). **No están cifradas con SQLCipher todavía.**
- **Modo invitado:** si no configurás `auth.config.json` o no iniciás sesión, la aplicación funciona al 100 % en modo invitado.
