# Проект

`AspNetJsonEngine` — прототип на ASP.NET Core 10 с Razor Pages, SQLite и EF Core. Публичные страницы `/`, `/about` и `/contacts` используют общий layout: он выбирает из БД HTML-виджеты по зоне и URL-шаблонам, а также SEO title и description. Данные создаются миграцией и idempotent seed при запуске; тесты покрывают matcher, выборку контента и рендеринг страниц.

# Render API

`renderapi` is an independent ASP.NET Core minimal API project that provides a stub for HTML rendering.

## Contract

- Endpoint: `POST /render?page={pageName}`
- Request body: a JSON model.
- `page` is a required query-string parameter. The stub accepts it for compatibility with the future renderer but does not yet use it.
- Response: `text/html; charset=utf-8` with the body `<html><json>JSON model from the request</json></html>`.

Example:

```http
POST /render?page=home
Content-Type: application/json

{"title":"Hello"}
```

returns:

```html
<html><json>{"title":"Hello"}</json></html>
```
