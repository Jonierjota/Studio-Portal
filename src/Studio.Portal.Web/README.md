# Studio.Portal.Web

Cliente Angular 22 del portal (español, componentes independientes, señales). Se compila dentro de `src/Studio.Portal.Api/wwwroot`
y el API lo sirve en el mismo origen, de modo que la sesión viaja solo en la cookie `HttpOnly` del portal y nunca hay tokens en el navegador.

```bash
npm ci
npm run build          # genera ../Studio.Portal.Api/wwwroot
npx ng test --watch=false
npm start              # servidor de desarrollo con proxy a https://localhost:5443 (proxy.conf.json)
```
