package io.github.ricardofsc10.offsideplayer.ui.settings

import io.github.ricardofsc10.offsideplayer.ui.text.trPlural
import io.github.ricardofsc10.offsideplayer.ui.text.tr
import io.github.ricardofsc10.offsideplayer.R
import androidx.annotation.PluralsRes
import androidx.annotation.StringRes
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.Column
import io.github.ricardofsc10.offsideplayer.ui.theme.Section
import io.github.ricardofsc10.offsideplayer.ui.theme.ScreenPadding
import io.github.ricardofsc10.offsideplayer.ui.theme.BroadcastHeader
import io.github.ricardofsc10.offsideplayer.ui.theme.BarButton
import io.github.ricardofsc10.offsideplayer.ui.theme.BarListItem
import io.github.ricardofsc10.offsideplayer.ui.theme.Pal
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.runtime.Composable
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.foundation.layout.width
import androidx.compose.ui.text.input.ImeAction
import io.github.ricardofsc10.offsideplayer.data.library.TextNormalizer
import io.github.ricardofsc10.offsideplayer.ui.components.TvTextField
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateMapOf
import androidx.compose.runtime.snapshots.SnapshotStateMap
import androidx.compose.ui.Alignment
import kotlinx.coroutines.delay
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import io.github.ricardofsc10.offsideplayer.data.library.VodKind
import io.github.ricardofsc10.offsideplayer.ui.AppViewModel
import io.github.ricardofsc10.offsideplayer.ui.RequestInitialFocus

private enum class CategoryTab(
    @StringRes private val labelRes: Int,
    @PluralsRes private val countRes: Int,
    val vodKind: VodKind?,
) {
    CHANNELS(R.string.tab_channels, R.plurals.channels_count, null),
    MOVIES(R.string.tab_movies, R.plurals.movies_count, VodKind.MOVIE),
    SERIES(R.string.tab_series, R.plurals.series_count, VodKind.SERIES),
    ;

    val label: String get() = tr(labelRes)

    fun count(n: Int): String = trPlural(countRes, n)
}

/** Uma linha da lista, igual para os três tipos. */
private data class CategoryLine(val id: String, val name: String, val count: Int, val hidden: Boolean)

/** Espera depois do último clique antes de gravar, para juntar vários cliques numa só escrita. */
private const val SAVE_DELAY_MS = 800L

@Composable
fun ManageCategoriesScreen(viewModel: AppViewModel) {
    var tab by remember { mutableStateOf(CategoryTab.CHANNELS) }
    val channels by viewModel.library.categories.collectAsStateWithLifecycle(initialValue = emptyList())
    val movies by viewModel.vod.movieCategories.collectAsStateWithLifecycle(initialValue = emptyList())
    val series by viewModel.vod.seriesCategories.collectAsStateWithLifecycle(initialValue = emptyList())

    // Cada escrita volta a contar os canais de todas as categorias, e a lista só mudava depois
    // disso. Agora a lista mostra logo a escolha, e as escritas juntam-se e gravam pouco depois.
    val shown = remember { mutableStateMapOf<CategoryTab, SnapshotStateMap<String, Boolean>>() }
    val unsaved = remember { mutableMapOf<CategoryTab, MutableMap<String, Boolean>>() }
    var edits by remember { mutableIntStateOf(0) }

    fun save() {
        unsaved.forEach { (kind, changes) ->
            if (changes.isEmpty()) return@forEach
            val batch = changes.toMap()
            when (val vodKind = kind.vodKind) {
                null -> viewModel.setCategoriesHidden(batch)
                else -> viewModel.setVodCategoriesHidden(vodKind, batch)
            }
            changes.clear()
        }
    }

    fun toggle(line: CategoryLine) {
        shown.getOrPut(tab) { mutableStateMapOf() }[line.id] = !line.hidden
        unsaved.getOrPut(tab) { mutableMapOf() }[line.id] = !line.hidden
        edits++
    }

    /** Esconde ou mostra várias de uma vez, por exemplo as que a pesquisa encontrou. Grava logo. */
    fun setSome(hidden: Boolean, targets: List<CategoryLine>) {
        val local = shown.getOrPut(tab) { mutableStateMapOf() }
        val pending = unsaved.getOrPut(tab) { mutableMapOf() }
        targets.forEach {
            local[it.id] = hidden
            pending[it.id] = hidden
        }
        save()
    }

    fun setAll(hidden: Boolean, lines: List<CategoryLine>) {
        unsaved[tab]?.clear()
        shown.getOrPut(tab) { mutableStateMapOf() }.apply { clear(); lines.forEach { put(it.id, hidden) } }
        when (val vodKind = tab.vodKind) {
            null -> viewModel.setAllCategoriesHidden(hidden)
            else -> viewModel.setAllVodCategoriesHidden(vodKind, hidden)
        }
    }

    LaunchedEffect(edits) {
        if (edits == 0) return@LaunchedEffect
        delay(SAVE_DELAY_MS)
        save()
    }
    // Ao sair do ecrã grava o que faltar. As escritas correm na sessão, por isso não se perdem.
    DisposableEffect(Unit) { onDispose { save() } }

    val dbLines = remember(tab, channels, movies, series) {
        when (tab) {
            CategoryTab.CHANNELS -> channels.map { CategoryLine(it.id, it.name, it.channelCount, it.hidden) }
            CategoryTab.MOVIES -> movies.map { CategoryLine(it.id, it.name, it.itemCount, it.hidden) }
            CategoryTab.SERIES -> series.map { CategoryLine(it.id, it.name, it.itemCount, it.hidden) }
        }
    }
    fun sortAlphabetically(lines: List<CategoryLine>) =
        viewModel.setCategoryOrder(tab.vodKind, lines.sortedBy { TextNormalizer.normalize(it.name) }.map { it.id })

    fun resetOrder() = viewModel.setCategoryOrder(tab.vodKind, null)

    val overrides = shown[tab]
    val lines = if (overrides.isNullOrEmpty()) dbLines else dbLines.map { line -> overrides[line.id]?.let { line.copy(hidden = it) } ?: line }
    // Quando a base de dados já tem o valor mostrado, a cópia local deixa de ser precisa.
    LaunchedEffect(dbLines) {
        val local = shown[tab] ?: return@LaunchedEffect
        dbLines.forEach { line ->
            if (local[line.id] == line.hidden && unsaved[tab]?.containsKey(line.id) != true) local.remove(line.id)
        }
    }

    var query by rememberSaveable { mutableStateOf("") }
    val searchKeys = remember(dbLines) { dbLines.associate { it.id to TextNormalizer.normalize(it.name) } }
    val needle = TextNormalizer.normalize(query)
    val listed = if (needle.isEmpty()) lines else lines.filter { searchKeys[it.id]?.contains(needle) == true }
    var hideNew by remember { mutableStateOf(viewModel.hideNewCategories) }

    val tabFocus = remember { FocusRequester() }
    RequestInitialFocus(tabFocus)

    // O cabeçalho fica fixo e só a lista desliza, para o relógio nunca sair do ecrã.
    Column(modifier = Modifier.fillMaxSize().padding(ScreenPadding)) {
        BroadcastHeader(current = Section.SETTINGS)
    LazyColumn(
        verticalArrangement = Arrangement.spacedBy(4.dp),
        modifier = Modifier.weight(1f).fillMaxWidth().padding(top = 12.dp),
    ) {
        item {
            Text(
                tr(R.string.manage_categories),
                style = MaterialTheme.typography.headlineMedium,
                modifier = Modifier.padding(top = 16.dp, bottom = 10.dp),
            )
        }
        item {
            Row(horizontalArrangement = Arrangement.spacedBy(12.dp), modifier = Modifier.padding(bottom = 12.dp)) {
                CategoryTab.entries.forEach { entry ->
                    BarButton(
                        onClick = { tab = entry },
                        selected = entry == tab,
                        modifier = if (entry == tab) Modifier.focusRequester(tabFocus) else Modifier,
                    ) { Text(entry.label) }
                }
            }
        }
        item {
            BarListItem(
                selected = false,
                onClick = {
                    hideNew = !hideNew
                    viewModel.setHideNewCategories(hideNew)
                },
                headlineContent = { Text(tr(R.string.hide_new_categories)) },
                supportingContent = { Text(tr(R.string.hide_new_categories_desc)) },
                trailingContent = {
                    Text(if (hideNew) tr(R.string.on) else tr(R.string.off), style = MaterialTheme.typography.titleMedium)
                },
                modifier = Modifier.padding(bottom = 8.dp),
            )
        }
        if (lines.isNotEmpty()) {
            item {
                // Para deixar só algumas: "Esconder todas", pesquisar o nome e "Mostrar estas".
                TvTextField(
                    label = tr(R.string.search_categories),
                    value = query,
                    onValueChange = { query = it },
                    imeAction = ImeAction.Search,
                    modifier = Modifier.width(520.dp).padding(bottom = 8.dp),
                )
            }
            item {
                Row(horizontalArrangement = Arrangement.spacedBy(12.dp), modifier = Modifier.padding(bottom = 8.dp)) {
                    if (needle.isEmpty()) {
                        BarButton(onClick = { setAll(true, lines) }) { Text(tr(R.string.hide_all)) }
                        BarButton(onClick = { setAll(false, lines) }) { Text(tr(R.string.show_all)) }
                        BarButton(onClick = { sortAlphabetically(lines) }) { Text(tr(R.string.sort_a_z)) }
                        BarButton(onClick = { resetOrder() }) { Text(tr(R.string.sort_provider)) }
                    } else {
                        BarButton(onClick = { setSome(true, listed) }) { Text(tr(R.string.hide_matching)) }
                        BarButton(onClick = { setSome(false, listed) }) { Text(tr(R.string.show_matching)) }
                    }
                    Text(
                        tr(R.string.categories_visible_count, lines.count { !it.hidden }, lines.size),
                        style = MaterialTheme.typography.titleMedium,
                        modifier = Modifier.align(Alignment.CenterVertically).padding(start = 8.dp),
                    )
                }
            }
            item {
                Text(
                    tr(R.string.categories_move_hint),
                    style = MaterialTheme.typography.bodyMedium,
                    color = Pal.Muted,
                    modifier = Modifier.padding(bottom = 8.dp),
                )
            }
        }
        if (lines.isEmpty()) {
            item { Text(tr(R.string.categories_none), style = MaterialTheme.typography.bodyLarge) }
        }
        items(listed, key = { "${tab.name}-${it.id}" }) { line ->
            BarListItem(
                selected = false,
                onClick = { toggle(line) },
                headlineContent = { Text(line.name, maxLines = 1) },
                supportingContent = { Text(tab.count(line.count)) },
                trailingContent = { Text(if (line.hidden) tr(R.string.hidden) else tr(R.string.visible), style = MaterialTheme.typography.titleMedium) },
            )
        }
    }
    }
}
