package io.github.ricardofsc10.offsideplayer.ui.components

import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.relocation.BringIntoViewRequester
import androidx.compose.foundation.relocation.bringIntoViewRequester
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.Stable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.input.key.KeyEventType
import androidx.compose.ui.input.key.key
import androidx.compose.ui.input.key.onPreviewKeyEvent
import androidx.compose.ui.input.key.type

/**
 * Mover categorias numa lista, como no ecrã inicial da TV: carregar sem largar o OK apanha uma,
 * as setas para cima e para baixo movem-na, e um clique (ou Back) fixa-a. A ordem nova só se grava
 * ao fixar, numa escrita.
 */
@Stable
class CategoryMover internal constructor(private val onDrop: (List<String>) -> Unit) {
    /** A categoria apanhada, ou nula. */
    var picked by mutableStateOf<String?>(null)
        private set

    /** Conta os passos, para a lista deslizar a cada um. */
    var moves by mutableIntStateOf(0)
        private set

    /** A ordem mostrada enquanto a base de dados ainda não tem a nova. */
    private val order = mutableStateListOf<String>()

    fun pick(id: String, currentIds: List<String>) {
        order.clear()
        order.addAll(currentIds)
        picked = id
    }

    fun move(up: Boolean) {
        val id = picked ?: return
        val from = order.indexOf(id)
        val to = if (up) from - 1 else from + 1
        if (from < 0 || to !in order.indices) return
        order.add(to, order.removeAt(from))
        moves++
    }

    fun drop() {
        picked ?: return
        picked = null
        onDrop(order.toList())
    }

    /** A lista pela ordem local. Uma categoria que entretanto apareça vai para o fim. */
    fun <T> arrange(items: List<T>, id: (T) -> String): List<T> {
        if (order.isEmpty()) return items
        val rank = order.withIndex().associate { it.value to it.index }
        return items.sortedBy { rank[id(it)] ?: Int.MAX_VALUE }
    }

    /** Quando a base de dados já mostra a ordem nova, a cópia local deixa de ser precisa. */
    internal fun settle(currentIds: List<String>) {
        if (picked == null && order.isNotEmpty() && currentIds == order.toList()) order.clear()
    }
}

/** [onDrop] recebe a ordem nova das categorias da lista, da primeira à última. */
@Composable
fun rememberCategoryMover(currentIds: List<String>, onDrop: (List<String>) -> Unit): CategoryMover {
    val latestDrop by rememberUpdatedState(onDrop)
    val mover = remember { CategoryMover { latestDrop(it) } }
    LaunchedEffect(currentIds) { mover.settle(currentIds) }
    return mover
}

/**
 * As teclas da linha da categoria [id] enquanto está apanhada. O foco não sai dela, e a lista
 * desliza para a manter à vista.
 */
@OptIn(ExperimentalFoundationApi::class)
@Composable
fun Modifier.movableCategory(mover: CategoryMover, id: String): Modifier {
    val isPicked = mover.picked == id
    val bringIntoView = remember { BringIntoViewRequester() }
    LaunchedEffect(isPicked, mover.moves) {
        if (isPicked) bringIntoView.bringIntoView()
    }
    return this
        .bringIntoViewRequester(bringIntoView)
        .onPreviewKeyEvent { event ->
            if (!isPicked) return@onPreviewKeyEvent false
            when (event.key) {
                Key.DirectionUp, Key.DirectionDown -> {
                    if (event.type == KeyEventType.KeyDown) mover.move(up = event.key == Key.DirectionUp)
                    true
                }
                Key.DirectionLeft, Key.DirectionRight -> true
                Key.Back -> {
                    if (event.type == KeyEventType.KeyUp) mover.drop()
                    true
                }
                else -> false
            }
        }
}
