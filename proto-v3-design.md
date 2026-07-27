# Proto v3: простой transport через `JsonContent`

## 1. Решение

V3 упрощает только путь подготовки запроса к RenderAPI. Собственная реализация
`HttpContent` удаляется: каждая Razor-зона сначала рендерится в обычную CLR
`string`, после чего стандартный `System.Net.Http.Json.JsonContent` сериализует
модель запроса непосредственно в поток `HttpClient`.

Под «своей реализацией контента» здесь понимаются
`RazorRenderHttpContent<TModel>` и обслуживающий его `ZoneRenderBuffer`.
Существующие `IContentService`, SQLite-модели, URL matcher и правила выбора SEO и
виджетов сохраняются.

Осознанный компромисс V3: по сравнению с V2 появляются итоговая строка и
краткоживущий `StringBuilder` для каждой зоны. Взамен удаляется большая часть
низкоуровневого transport-кода, а сериализация, escaping, UTF-8 и backpressure
передаются стандартной библиотеке. Решение рассчитано на небольшие и средние
зоны. Мегабайтные зоны поддерживаются функционально, но больше не являются
allocation-friendly сценарием.

## 2. Цели

- Удалить собственные `HttpContent`, `TextWriter`-буфер, работу с
  `ArrayPool<T>`, `PipeWriter` и сегментированными JSON-строками.
- Сохранить текущий wire contract RenderAPI и поведение публичных страниц.
- Сделать основной request path линейным и читаемым в одном методе executor-а.
- Не создавать целую JSON-строку или `byte[]` с телом запроса в коде приложения.
- Ограничить лишнее давление на GC простыми решениями, не возвращая сложный
  pooling и собственную сериализацию.
- Сохранить единый timeout, корректную отмену, валидацию ответа и потоковое
  копирование HTML-ответа пользователю.

## 3. Не цели

- Сохранение гарантий V2 об отсутствии агрегированной строки зоны и больших
  transport-буферов.
- Оптимизация RenderAPI или изменение его шаблонов.
- Изменение правил URL matching, выборки контента, порядка виджетов и trusted HTML.
- Параллельный рендеринг зон.
- Поддержка автоматических retry или локального fallback-rendering.
- Native AOT. Поэтому source-generated JSON metadata не является обязательной
  частью V3.

## 4. Внешний контракт

Endpoint не меняется:

```http
POST /render?page=about
Content-Type: application/json; charset=utf-8

{
  "data": {},
  "zones": {
    "Seo": "<title>О нас — Json Engine</title>",
    "Header": "<header>...</header>",
    "AfterContent": ""
  }
}
```

Инварианты контракта:

- `page` обязателен и добавляется через `QueryHelpers.AddQueryString`;
- `data` содержит page model;
- `zones` — JSON object, значения которого являются завершёнными HTML-строками;
- имена зон регистрозависимы: `Seo`, `Header`, `AfterContent`;
- порядок свойств детерминирован для диагностики, но RenderAPI от него не зависит;
- ответ RenderAPI по-прежнему должен быть `200 OK` и
  `text/html; charset=utf-8`.

## 5. Поток выполнения

```text
HomeController
  -> RenderApiResult<TModel>
  -> RenderApiResultExecutor
       -> PageZonePlanFactory / IContentService
       -> RazorZoneRenderer: zone plan -> string
       -> RenderApiRequest<TModel>
       -> JsonContent.Create(...)
       -> RenderApiClient / HttpClient
  -> поток ответа RenderAPI копируется в HttpResponse.Body
```

Executor выполняет операции в следующем порядке:

1. Проверяет `PageName`, `DefaultTitle` и page model.
2. Создаёт linked token из `HttpContext.RequestAborted` и
   `RenderApiOptions.EndToEndTimeout`.
3. Получает три упорядоченных `ZoneRenderPlan` у существующего factory.
4. Последовательно рендерит каждый plan в `string` и добавляет её в словарь зон.
5. Создаёт `RenderApiRequest<TModel>` и стандартный `JsonContent`.
6. Отправляет запрос с `ResponseHeadersRead`.
7. Проверяет status/content type и потоково копирует upstream HTML в публичный
   response.

Все зоны полностью готовы до открытия исходящего request body. Поэтому ошибка
локального Razor больше не может оказаться внутри исключения сериализации
`HttpClient`; отдельный обход цепочки исключений в поисках
`ZoneRenderingException` для этого случая не нужен.

## 6. Контракты приложения

### 6.1 MVC result

`RenderApiResult<TModel>` сохраняется: он явно обозначает удалённый rendering на
уровне controller action. `JsonTypeInfo<TModel>` удаляется.

```csharp
public sealed class RenderApiResult<TModel> : IActionResult
{
    public required string PageName { get; init; }
    public required TModel Data { get; init; }
    public required string DefaultTitle { get; init; }

    public Task ExecuteResultAsync(ActionContext context) =>
        context.HttpContext.RequestServices
            .GetRequiredService<IRenderApiResultExecutor>()
            .ExecuteAsync(context, this, context.HttpContext.RequestAborted);
}
```

Текущие actions остаются короткими:

```csharp
private static RenderApiResult<EmptyPageData> Render(
    string pageName,
    string defaultTitle) => new()
{
    PageName = pageName,
    Data = default,
    DefaultTitle = defaultTitle
};
```

### 6.2 Модель исходящего запроса

```csharp
internal sealed record RenderApiRequest<TModel>(
    TModel Data,
    Dictionary<string, string> Zones);
```

Используется конкретный `Dictionary<string, string>` с
`StringComparer.Ordinal`, начальной ёмкостью `zones.Count` и добавлением в порядке
zone plan. Это маленькая фиксированная allocation на request; отдельная иерархия
DTO для трёх зон не даёт значимого выигрыша и усложняет добавление новой зоны.

Сериализация использует один общий экземпляр `JsonSerializerOptions`, созданный
при старте и больше не изменяемый:

```csharp
internal static class RenderJson
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
}
```

Web defaults дают `data` и `zones` в camelCase. Dictionary keys не
преобразуются, поэтому имена зон остаются `Seo`, `Header`, `AfterContent`.
Metadata для каждого закрытого `RenderApiRequest<TModel>` строится один раз и
кэшируется `System.Text.Json`. Source generation можно вернуть только после
профилирования; в V3 стоимость и API-сложность обязательного
`JsonTypeInfo<RenderApiRequest<TModel>>` не оправданы тремя текущими страницами с
пустой моделью.

`UnsafeRelaxedJsonEscaping` сохраняется, потому что payload является внутренним
`application/json`: это уменьшает escaping для HTML и не меняет HTML encoding в
Razor. Полученные JSON-байты нельзя вставлять напрямую в HTML или JavaScript.

## 7. Рендеринг зоны в строку

Интерфейс renderer-а становится возвращающим строку:

```csharp
public interface IRazorZoneRenderer
{
    Task<string> RenderAsync(
        ActionContext actionContext,
        ZoneRenderPlan zone,
        CancellationToken cancellationToken);
}
```

Базовая реализация использует только framework-типы:

```csharp
public async Task<string> RenderAsync(
    ActionContext actionContext,
    ZoneRenderPlan zone,
    CancellationToken cancellationToken)
{
    cancellationToken.ThrowIfCancellationRequested();

    using var output = new StringWriter(CultureInfo.InvariantCulture);
    var viewContext = CreateViewContext(actionContext, zone, output);
    await viewContext.View.RenderAsync(viewContext);

    cancellationToken.ThrowIfCancellationRequested();
    return output.ToString();
}
```

V3 не ограничивает длину зоны в коде приложения. Проверка после rendering не
защищает от роста `StringBuilder`, а строгая проверка каждого `Write` потребовала
бы собственного `TextWriter` и вернула бы удаляемую сложность. Шаблоны и данные
зон принадлежат приложению; размер контролируется метриками и эксплуатационными
правилами, а не transport-реализацией.

Намеренно не используются:

- pool для `StringBuilder`: он рискует долго удерживать большие buffers и требует
  политики сброса;
- заранее вычисленная большая capacity: оценка неточна, а единый большой
  `char[]` быстрее попадает в LOH;
- `Task.WhenAll`: три одновременных builder-а повышают peak memory, а request-scoped
  MVC-сервисы не обязаны поддерживать параллельное использование;
- `IHtmlContent.ToString()`: View Component продолжает исполняться обычным Razor
  host partial и пишет в тот же `StringWriter`.

Зоны рендерятся последовательно. Builder предыдущей зоны становится доступен для
GC сразу после получения итоговой строки; до конца HTTP send удерживаются только
сами строки зон и page model.

## 8. `JsonContent`

Создание request body находится в executor-е и занимает несколько строк:

```csharp
var zones = new Dictionary<string, string>(plans.Count, StringComparer.Ordinal);
foreach (var plan in plans)
{
    var html = await zoneRenderer.RenderAsync(actionContext, plan, linkedToken);
    zones.Add(plan.Name, html);
}

var payload = new RenderApiRequest<TModel>(result.Data, zones);
using var content = JsonContent.Create(payload, options: RenderJson.Options);
using var upstream = await renderApiClient.SendAsync(
    result.PageName,
    content,
    linkedToken);
```

`JsonContent` устанавливает JSON content type и сериализует объект в stream,
предоставленный `HttpClient`. Код V3 не вызывает `JsonSerializer.Serialize` в
`string`, `SerializeToUtf8Bytes`, `ReadAsStringAsync` или `ByteArrayContent`.

Это не означает zero-copy и не даёт гарантий V2. `System.Text.Json` выполняет
UTF-16 -> UTF-8 transcoding, JSON escaping и может арендовать или увеличивать
внутренний buffer для большого строкового token. Эти buffers принадлежат
framework, а их фактический размер проверяется benchmark-ом на выбранной версии
.NET. V3 намеренно не подменяет этот механизм собственным writer-ом.

Redirects остаются отключёнными, retry для POST отсутствуют. Следовательно,
payload не сериализуется повторно в нормальном request path.

## 9. Память и GC

Для зоны длиной `N` UTF-16 символов основной ожидаемый budget таков:

| Объект | Lifetime | Оценка |
|---|---|---:|
| Внутренние chunks `StringBuilder` | только Razor render зоны | около `2N` байт плюс overhead |
| Итоговая `string` зоны | до завершения upstream request | около `2N` байт плюс overhead |
| JSON buffer `System.Text.Json` | во время send | зависит от escaping и реализации runtime |
| `Dictionary` и request DTO | до завершения send | малая постоянная величина |

При `ToString()` chunks builder-а и итоговая строка кратковременно существуют
одновременно. Строка размером примерно от 42 тысяч символов обычно попадает в
LOH из-за порога около 85 KB. Поэтому нормальный эксплуатационный профиль V3 —
десятки килобайт на зону, а не сотни килобайт или мегабайты.

Простые меры против лишнего GC:

- рендерить зоны строго последовательно;
- не собирать весь JSON в `string`/`byte[]`;
- не копировать dictionary и zone strings между слоями;
- не применять LINQ на горячем цикле рендеринга;
- не pool-ить потенциально большие `StringBuilder`;
- сохранить метрику размера каждой зоны;
- держать page data компактной; крупный HTML относится к зонам;
- не логировать zone HTML или сериализованный request.

Benchmark после реализации V3 показывает цену компромисса. Для сравнения
использованы сохранённые результаты segmented V2 на той же машине и runtime:

| Размер Header | V2 segmented | V3 `JsonContent` |
|---:|---:|---:|
| 10 000 chars | 2.07 KB / 13.93 us | 40.51 KB / 27.01 us |
| 100 000 chars | 3 KB / 124.92 us | 392.93 KB / 290.61 us |
| 1 000 000 chars | 3 KB / 1230.23 us | 3908.34 KB / 3630.62 us |

V3 примерно в 2–3 раза медленнее segmented V2 на этом синтетическом сценарии,
а allocations соответствуют двум UTF-16 представлениям зоны. При этом абсолютное
время для 10K остаётся десятками микросекунд. Это приемлемая цена только при
умеренном размере зон. Если production-профиль регулярно превышает 40–100 тысяч
символов на зону, выбор V3 нужно пересмотреть на основании нагрузки, а не
постепенно восстанавливать отдельные части V2.

## 10. Лимиты

В `RenderApiOptions` остаются:

- `BaseAddress`;
- `EndToEndTimeout`.

Удаляются:

- `MaxZoneChars`: post-render проверка не ограничивает память, а bounded writer
  противоречит цели упрощения;
- `MaxSourceDescriptors`: в V3 нет descriptor slabs;
- `MaxRequestBytes`: точный подсчёт потребовал бы собственной сериализации либо
  двойной сериализации и противоречил бы выбранному упрощению.

Для защиты RenderAPI от общего размера тела используются его server/proxy
request-body limits. Они не предотвращают локальную материализацию большой зоны,
поэтому p95/p99 размера зон и GC являются обязательными operational metrics. Page
model в текущем прототипе пустая; при добавлении неограниченных строк или
коллекций в `data` требуется отдельный review.

## 11. Ошибки и cancellation

Единый linked token покрывает content selection, Razor render, HTTP send,
получение headers и копирование response body. `StringWriter` синхронный и сам не
может прервать один длинный синхронный `Write`; token проверяется до и после
`IView.RenderAsync`, а async View Components получают его через существующий
`IRenderExecutionContext`.

Классификация остаётся прежней, кроме упрощения локальных ошибок:

| Ошибка | Публичное поведение |
|---|---|
| Content selection / Razor | `500` до начала response |
| Connect/DNS/protocol RenderAPI | `502 Bad Gateway` |
| Невалидный status или content type RenderAPI | `502 Bad Gateway` |
| End-to-end timeout до начала response | `504 Gateway Timeout` |
| Caller cancellation | прекратить работу, не создавать новый `5xx` |
| Ошибка после начала публичного response | abort connection |

Поскольку весь локальный render предшествует `SendAsync`, локальные исключения не
нужно искать внутри `HttpRequestException`. Логи содержат page, zone, outcome,
размер и тип исключения, но не HTML, SEO-текст, JSON или upstream body.

## 12. Наблюдаемость

Сохраняются activity и низкокардинальные metrics V2:

- общее время render request и outcome;
- Razor duration и число символов по имени зоны;
- upstream status и время до headers;
- timeout/cancellation/upstream failure counts.

Метрика точного числа исходящих JSON bytes удаляется из application-level writer,
потому что собственного writer-а больше нет. При необходимости фактический размер
измеряется на стороне RenderAPI/proxy либо диагностическим `HttpMessageHandler`, а
не повторной сериализацией в production path.

Практический alert для V3 должен отслеживать p95/p99 размера зоны и долю зон больше
40 000 символов: это ранний индикатор регулярных LOH allocations.

## 13. Тестирование

### Unit tests

- `RazorZoneRenderer` возвращает точную строку для пустой, обычной и большой зоны;
- SEO по-прежнему HTML-encoded, trusted widget HTML не encoded;
- View Component рендерится через host partial в ту же строку;
- порядок виджетов сохраняется;
- cancellation до/после Razor render наблюдается;
- factory возвращает ровно три уникальные зарезервированные зоны в нужном порядке.

### HTTP contract tests

- request — `POST /render?page=...`;
- content type — JSON UTF-8;
- desериализованные `data` и `zones` совпадают с ожидаемыми;
- кавычки, backslash, control characters, Cyrillic, emoji и HTML round-trip;
- zone names сохраняют регистр;
- запрос не использует целую JSON-строку или `ByteArrayContent`;
- redirects и retries отсутствуют;
- upstream response остаётся потоковым.

### Integration tests

Сохраняются сценарии `/`, `/about`, `/contacts`, SEO fallback, выбор виджетов,
передача HTML RenderAPI, timeout, caller cancellation, upstream status/content
type и abort после старта response. Тесты, специфичные для
`ZoneRenderBuffer`, segmented JSON и повторной сериализации custom content,
удаляются.

### Benchmarks

Новый benchmark должен измерять полный путь
`StringWriter -> string zones -> JsonContent.CopyToAsync(Stream.Null)` для 10 KB,
100 KB и 1 MB, отдельно для direct partial и View Component. Сравнение выполняется
с сохранёнными результатами V2.

Измеряются allocated bytes/op, Gen0/1/2, throughput, p95, LOH allocations и peak
working set при конкурентных запросах. Критерии принятия V3:

- для типичного payload проекта latency и throughput признаны достаточными в
  end-to-end тесте;
- код приложения не создаёт агрегированную JSON `string` или `byte[]`;
- allocations растут примерно линейно от суммарного числа символов зон без
  необъяснимых дополнительных полных копий;
- при ожидаемой concurrency нет неприемлемого роста Gen2 pause time и working set;
- telemetry позволяет обнаружить уход контента из предполагаемого диапазона.

Без данных о целевом RPS и размере production-зон фиксированный процентный
performance gate не задаётся. Решение принимается по реальному распределению,
а не только по синтетическому случаю 1 MB.

## 14. Миграция с V2

1. До изменений сохранить результаты существующего V2 benchmark.
2. Изменить `IRazorZoneRenderer` так, чтобы он возвращал `Task<string>`, и обновить
   его Razor-тесты.
3. Добавить `RenderApiRequest<TModel>` и единые `RenderJson.Options`.
4. В executor-е последовательно материализовать dictionary зон и создавать
   `JsonContent`.
5. Удалить `JsonTypeInfo<TModel>` из `RenderApiResult<TModel>` и actions; удалить
   `RenderJsonContext`, если он больше нигде не нужен.
6. Удалить `RazorRenderHttpContent<TModel>`, `ZoneRenderBuffer`,
   `ZoneCharSource`, `MaxZoneChars`, `MaxSourceDescriptors` и `MaxRequestBytes`.
7. Упростить обработку ошибок, удалив classification исключений custom content.
8. Заменить buffer/segmentation tests на JSON contract и allocation benchmarks.
9. Прогнать unit, integration и benchmark suites, затем зафиксировать фактический
   рабочий диапазон размера зон в конфигурации окружения.

Изменение wire contract не требуется, поэтому AspNetJsonEngine и RenderAPI можно
разворачивать независимо. Автоматического fallback на V2 нет: rollback выполняется
версией приложения.

## 15. Итоговые инварианты

- RenderAPI владеет итоговым page template; AspNetJsonEngine формирует page data и
  HTML зон.
- Controller явно выбирает remote rendering через `RenderApiResult<TModel>`.
- Каждая зона существует как одна CLR `string` и одна JSON string на wire.
- Исходящее тело создаётся стандартным `JsonContent`; собственных наследников
  `HttpContent` нет.
- Код приложения не материализует весь JSON request в `string` или `byte[]`.
- Зоны рендерятся последовательно и полностью до `SendAsync`.
- Razor отвечает за HTML encoding; `System.Text.Json` — за JSON escaping и UTF-8.
- SEO encoded, только доверенный HTML виджетов проходит через `Html.Raw`.
- Один end-to-end token управляет всем request path.
- Retry, redirect и local fallback отсутствуют.
- V3 оптимизирован для простоты и умеренных зон; большие зоны являются явно
  измеряемым исключением, а не скрытой performance-гарантией.
