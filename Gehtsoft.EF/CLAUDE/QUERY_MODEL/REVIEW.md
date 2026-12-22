# Ревью ветки `query-model`: что осталось сделать

Ревью относительно `master`, 2026-12-21, по коммиту `78dd4c6`; номера строк — на этот коммит. Здесь разделы 2–5, нумерация исходная. Раздел 1 (дефекты) исправляется отдельно. Найдено чтением кода и поиском. Пути, где не сказано иное, от `Gehtsoft.EF.Db.SqlDb/`.

## 2. SOLID

1. **Нижний слой зависит от верхнего (DIP).** `SqlGenerator.Rewrite` напрямую вызывает `EntityQueries.DynamicPropertyLowering` (`SqlGenerator.cs:145`), а `SqlDynamicPropertyRef` входит в общий visitor. Общий проход понижения предусмотрен дизайном, но зависимость можно развернуть: пусть сущностный слой передаёт свой проход генератору.
2. **Пустой публичный интерфейс (LSP/OCP).** Из `IInQueryFieldReference` убрали `Alias`, и он ничего не обещает. `ConditionBuilder.cs:343` проверяет конкретный тип `ConditionEntityQueryBase.InQueryName` из верхнего слоя. Лучше дать интерфейсу внутренний контракт «верни выражение».
3. **`AQueryBuilder` перегружен (SRP).** В нём текст, скомпилированная команда, опции, два флага переписывания, заморозка и `BeforeEmbed`. `MultiSqlQueryBuilder.PrepareQuery` временно подменяет `CompileOptions` у чужих билдеров; опции лучше передавать аргументом.
4. **Флаги `NeedsLowering` и `NormalizesBooleans` копируются вручную** примерно в десяти местах. Одно забытое место даст неверный SQL. Нужен один метод `CopyMarksFrom`.
5. **Компиляция меняет модель.** `SqlWriter.RememberNames` пишет `SqlSource.WrittenName`, хотя по дизайну компиляция ничего не меняет. При параллельной компиляции общих узлов это гонка. Имена лучше хранить в `CompiledCommand`.

## 3. Повторяемый код

**Появилось в ветке:**

1. **«Сначала спросить диалект».** Текст рендерится и выбрасывается ради исключения, затем строится узел. Около 20 вызовов в `ConditionBuilder`, `SelectQueryBuilder`, `InsertQueryBuilder`, `UpdateQueryBuilder` и `EntityQueryConditionBuilder`. Хватит одного `generator.EnsureSupported(node)`. Это самое выгодное упрощение.
2. **`Value(object)` и `AsCondition` почти дословно повторены** в OData (`ODataToQuery.cs:422, 447`) и SQL-парсере (`StatementRunners.cs:426, 448`). То же правило для условий уже есть в `SqlRewrites.cs:192`, и оба потребителя его включают, так что их `AsCondition`, вероятно, лишний.
3. **Обёртка `FromWkb`** есть и в билдерах insert/update, и в `SqlRewrites.WrapGeometryValues`. По дизайну она должна быть только в переписывании.
4. **`RenderDropIndex` в Postgres и SQLite идентичен**, а проверка на пространственный индекс повторена и в других драйверах.
5. **Две фабрики выражений**, `SqlFactory` и `SqlExpr.Factory`. Кроме того, `Like`, `Concat` и агрегаты можно записать двумя разными узлами.
6. **Три проверки идентификаторов:** `SqlNames.IsName`, `gIdentifier`, `gName`.
7. **`RenderCondition`, `RenderValue` и `RenderExpr`** — один и тот же метод (`SqlGenerator.cs:728-733`).

**Было и в `master`, чинить попутно:**
- `IncludeOnly` в двух insert-билдерах;
- `alias = $"column{++mColumnAlias}"` 9 раз;
- выбор типа колонки по внешнему ключу 4 раза в `SelectEntitiesQueryBase`;
- пары `SaveDynamicProperties` / `SaveDynamicPropertiesAsync`;
- поиск колонки в OData;
- ручной цикл вместо `string.Join` для `CONCAT` в MSSQL и MySQL.

## 4. YAGNI

**Можно удалять:**
- `CompiledCommand.Diagnostics` (всегда пуст) и `GeneratedKeyParameter` (всегда `null`).
- `AQueryBuilder.CompiledPrefix`: четыре записи и ни одного чтения.

**Используется только в тестах:**
- `SqlCompileOptions.Freeze`, `SqlResultColumn.AddedColumn`, текстовый конструктор `SqlCreateView`.
- `SqlGenerator.DdlSteps`, `ParameterPrefix` и `TableAliasKeyword`.
- Статический хук `SqlDbQuery.CommandObserver` в рабочем коде.

**Предусмотрено дизайном, но не создаётся ни одним рабочим путём:** `SqlCte`/`SqlCteSource`, `SqlNamedCall`, `SqlBatch`. Для пакетов фактически работает `MultiSqlQueryBuilder`, то есть механизмов два.

**Временное, ставшее постоянным:** `BuilderLayout` с пометкой TRANSITIONAL.

## 5. Мелочи

- 137 строк рабочего кода ссылаются на «Phase N». Часть уже неверна: во всех пяти генераторах написано «move here during Phase 2».
- Документация публичного `AddGeometryValueToResultset` прилипла к внутреннему методу (`SelectQueryBuilder.cs:556-580`). В `SqlGenerator.Ddl.cs:99` два `<summary>` подряд. (Второе исправлено вместе с дефектами раздела 1.)
- `DESIGN.md` всё ещё помечен «DRAFT, not yet approved, no code».
- В `*Connection.cs` для MSSQL, MySQL и SQLite CRLF заменён на LF. Поэтому diff и blame показывают переписанные файлы, хотя правок там 30–47 строк.
