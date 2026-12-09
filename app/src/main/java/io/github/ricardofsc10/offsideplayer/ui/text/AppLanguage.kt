package io.github.ricardofsc10.offsideplayer.ui.text

import android.app.Activity
import android.content.Context
import android.content.Intent
import android.content.res.Configuration
import androidx.annotation.PluralsRes
import androidx.annotation.StringRes
import io.github.ricardofsc10.offsideplayer.BuildConfig
import java.util.Locale

/**
 * As regras da escolha de língua, sem Android para se poderem testar. Uma escolha é a etiqueta da
 * língua (en, pt-PT, ar), ou nula para seguir o aparelho.
 */
object LanguageChoices {
    /** values-pt é português de Portugal. Sem a região, as datas sairiam como no Brasil. */
    private val REGIONS = mapOf("pt" to "pt-PT")

    /** As línguas com tradução, a partir dos nomes das pastas: o inglês primeiro, as outras por ordem. */
    fun fromFolders(folders: String): List<String> =
        folders.split(",").filter(String::isNotBlank).map { REGIONS[it] ?: it }

    /** A escolha guardada. As versões até à 0.3 guardavam o nome de uma lista fixa. */
    fun stored(value: String?, available: List<String>): String? = when (value) {
        null, "AUTOMATIC" -> null
        "PORTUGUESE" -> "pt-PT"
        "ENGLISH" -> "en"
        else -> value
    }?.takeIf { it in available }

    /**
     * A opção ao lado, com as setas: automática, depois cada língua, e de volta ao princípio.
     * Para trás com [forward] falso.
     */
    fun step(current: String?, available: List<String>, forward: Boolean = true): String? {
        val options = listOf(null) + available
        val index = options.indexOf(current).coerceAtLeast(0)
        return options[Math.floorMod(index + if (forward) 1 else -1, options.size)]
    }

    /** O nome de uma língua escrito nela própria, para quem não lê a atual a encontrar. */
    fun nativeName(tag: String): String {
        val locale = Locale.forLanguageTag(tag)
        return locale.getDisplayLanguage(locale).replaceFirstChar { it.titlecase(locale) }
    }
}

/**
 * A língua da app, que pode ser diferente da do aparelho: muitas TVs em Portugal estão em inglês.
 * Fica em SharedPreferences porque tem de se ler antes de haver qualquer ecrã.
 */
object AppLanguage {
    /** As línguas da app, uma por cada pasta values-xx. Ver CONTRIBUTING.md. */
    val available: List<String> = LanguageChoices.fromFolders(BuildConfig.LANGUAGES)

    private const val PREFS = "language"
    private const val KEY = "choice"

    private lateinit var resourcesContext: Context

    /** Para usar em `attachBaseContext` da app e da atividade. */
    fun wrap(base: Context): Context {
        val tag = read(base) ?: return base
        val locale = Locale.forLanguageTag(tag)
        Locale.setDefault(locale)
        val config = Configuration(base.resources.configuration).apply { setLocale(locale) }
        return base.createConfigurationContext(config)
    }

    /** Guarda o contexto com a língua certa, para os textos fora dos ecrãs. */
    fun install(context: Context) {
        resourcesContext = context
    }

    /** A língua escolhida, ou nula para seguir o aparelho. */
    fun read(context: Context): String? =
        LanguageChoices.stored(context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).getString(KEY, null), available)

    /** Muda a língua e abre a app de novo, que é a única forma de todos os textos mudarem. */
    fun change(activity: Activity, choice: String?) {
        activity.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit().putString(KEY, choice).commit()
        val intent = Intent(activity, activity.javaClass).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_CLEAR_TASK)
        activity.startActivity(intent)
        Runtime.getRuntime().exit(0)
    }

    /** A língua em uso, para as datas. */
    val locale: Locale get() = resourcesContext.resources.configuration.locales[0]

    fun string(@StringRes id: Int, vararg args: Any): String = resourcesContext.getString(id, *args)

    fun plural(@PluralsRes id: Int, count: Int, vararg args: Any): String =
        resourcesContext.resources.getQuantityString(id, count, *(if (args.isEmpty()) arrayOf<Any>(count) else args))
}

/** Um texto da app, na língua escolhida. */
fun tr(@StringRes id: Int, vararg args: Any): String = AppLanguage.string(id, *args)

fun trPlural(@PluralsRes id: Int, count: Int): String = AppLanguage.plural(id, count)
