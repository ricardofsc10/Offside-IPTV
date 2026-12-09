package io.github.ricardofsc10.offsideplayer.ui

import io.github.ricardofsc10.offsideplayer.ui.text.tr
import io.github.ricardofsc10.offsideplayer.R
import android.app.Application
import android.net.ConnectivityManager
import android.net.Network
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import io.github.ricardofsc10.offsideplayer.data.accounts.Account
import io.github.ricardofsc10.offsideplayer.data.accounts.AccountList
import io.github.ricardofsc10.offsideplayer.data.accounts.AccountStore
import io.github.ricardofsc10.offsideplayer.data.accounts.Accounts
import io.github.ricardofsc10.offsideplayer.data.library.ChannelRow
import io.github.ricardofsc10.offsideplayer.data.library.ProgressKind
import io.github.ricardofsc10.offsideplayer.data.library.VodItem
import io.github.ricardofsc10.offsideplayer.data.library.VodKind
import io.github.ricardofsc10.offsideplayer.data.settings.PlayerSettings
import io.github.ricardofsc10.offsideplayer.data.settings.SettingsStore
import io.github.ricardofsc10.offsideplayer.data.settings.FormatPreference
import io.github.ricardofsc10.offsideplayer.data.xtream.ConnectionReport
import io.github.ricardofsc10.offsideplayer.data.xtream.ConnectionTest
import io.github.ricardofsc10.offsideplayer.data.xtream.ServerAddress
import io.github.ricardofsc10.offsideplayer.player.StreamPlan
import io.github.ricardofsc10.offsideplayer.ui.text.trPlural
import java.text.DateFormat
import java.util.Date
import kotlinx.coroutines.Job
import io.github.ricardofsc10.offsideplayer.data.xtream.XtreamClient
import io.github.ricardofsc10.offsideplayer.data.xtream.XtreamCredentials
import io.github.ricardofsc10.offsideplayer.data.xtream.XtreamException
import io.github.ricardofsc10.offsideplayer.diagnostics.DiagnosticReport
import io.github.ricardofsc10.offsideplayer.diagnostics.Diagnostics
import io.github.ricardofsc10.offsideplayer.diagnostics.ReportContext
import io.github.ricardofsc10.offsideplayer.player.SessionStore
import android.os.Build
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.util.UUID
import java.util.concurrent.TimeUnit
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch
import okhttp3.OkHttpClient

/** O texto do relatório e os dois destinos: uma issue no GitHub ou um email. */
data class DiagnosticExport(val text: String, val issueUrl: String, val mailUrl: String)

sealed interface AppState {
    data object Starting : AppState

    /**
     * O formulário de uma conta. Sem [editingId], acrescenta uma conta nova. [canCancel] é falso
     * quando não há nenhuma conta para onde voltar.
     */
    data class Login(
        val name: String = "",
        val server: String = "",
        val username: String = "",
        val password: String = "",
        val error: String? = null,
        val progress: String? = null,
        val editingId: String? = null,
        val canCancel: Boolean = false,
        val mode: LoginMode = LoginMode.XTREAM,
        val hideNewCategories: Boolean = false,
        /** O passo do teste de ligação que está a correr. */
        val testing: String? = null,
        val test: TestOutcome? = null,
    ) : AppState

    /** [openSettings] abre logo as Definições, ao voltar do formulário de uma conta. */
    data class Main(val session: AccountSession, val openSettings: Boolean = false) : AppState
}

/** Servidor, utilizador e password em campos separados, ou só o link M3U do fornecedor. */
enum class LoginMode { XTREAM, M3U }

/** O que está escrito no formulário da conta. */
data class LoginInput(
    val mode: LoginMode,
    val name: String,
    val server: String,
    val username: String,
    val password: String,
    val hideNewCategories: Boolean,
)

/**
 * As credenciais do formulário, ou `null` se faltar alguma. Um link M3U do fornecedor já traz o
 * utilizador e a password; no modo de servidor, os campos vazios também se tiram do link.
 */
internal fun credentialsFrom(input: LoginInput): XtreamCredentials? {
    val normalized = ServerAddress.normalize(input.server) ?: return null
    val fromLink = ServerAddress.credentialsIn(input.server)
    val (user, pass) = when (input.mode) {
        LoginMode.M3U -> fromLink ?: return null
        LoginMode.XTREAM ->
            input.username.trim().ifEmpty { fromLink?.first.orEmpty() } to input.password.ifEmpty { fromLink?.second.orEmpty() }
    }
    if (user.isEmpty() || pass.isEmpty()) return null
    return XtreamCredentials(normalized, user, pass)
}

data class TestOutcome(val ok: Boolean, val lines: List<String>)

@Suppress("TooManyFunctions")
class AppViewModel(private val application: Application) : AndroidViewModel(application) {
    val http: OkHttpClient = OkHttpClient.Builder()
        .connectTimeout(10, TimeUnit.SECONDS)
        .readTimeout(30, TimeUnit.SECONDS)
        .build()
    private val accountStore = AccountStore(application)
    private val settingsStore = SettingsStore(application)

    val client = XtreamClient(http)

    /** Só guarda alguma coisa com o diagnóstico ligado. */
    val sessions: SessionStore get() = Diagnostics.sessions

    val settings: StateFlow<PlayerSettings?> = settingsStore.settings
        .stateIn(viewModelScope, SharingStarted.Eagerly, null)

    var state by mutableStateOf<AppState>(AppState.Starting)
        private set

    var accounts by mutableStateOf(AccountList())
        private set

    private var session: AccountSession? = null

    // O resto da app fala com a conta ativa através destes atalhos.
    private val active: AccountSession get() = checkNotNull(session) { "no active account" }
    val library get() = active.library
    val vod get() = active.vod
    val movieBrowser get() = active.movieBrowser
    val seriesBrowser get() = active.seriesBrowser
    val epg get() = active.epg
    val guide get() = active.guide
    val epgState get() = active.epgState
    val syncState get() = active.syncState
    val vodSyncState get() = active.vodSyncState
    val categoryChannels get() = active.categoryChannels
    val searchResults get() = active.searchResults
    val searchQuery get() = active.searchQuery

    fun openCategory(id: String) = active.openCategory(id)
    fun reloadCategoryAround(channel: ChannelRow) = active.reloadCategoryAround(channel)
    fun setSearchQuery(query: String) = active.setSearchQuery(query)
    fun setFavorite(streamId: Long, favorite: Boolean) = active.setFavorite(streamId, favorite)
    fun syncIfDue() = active.syncIfDue()
    fun syncNow() = active.syncNow()
    fun setVodFavorite(item: VodItem, favorite: Boolean) = active.setVodFavorite(item, favorite)
    fun removeFromContinue(item: VodItem) = active.removeFromContinue(item)
    fun setVodCategoriesHidden(kind: VodKind, changes: Map<String, Boolean>) = active.setVodCategoriesHidden(kind, changes)
    fun setAllVodCategoriesHidden(kind: VodKind, hidden: Boolean) = active.setAllVodCategoriesHidden(kind, hidden)
    fun setCategoriesHidden(changes: Map<String, Boolean>) = active.setCategoriesHidden(changes)
    fun setAllCategoriesHidden(hidden: Boolean) = active.setAllCategoriesHidden(hidden)
    fun setCategoryOrder(kind: VodKind?, orderedIds: List<String>?) = active.setCategoryOrder(kind, orderedIds)
    fun saveProgress(kind: ProgressKind, id: Long, seriesId: Long?, positionMs: Long, durationMs: Long) =
        active.saveProgress(kind, id, seriesId, positionMs, durationMs)

    fun updateSettings(settings: PlayerSettings) {
        viewModelScope.launch { settingsStore.update(settings) }
    }

    private val connectivity = application.getSystemService(ConnectivityManager::class.java)
    private val networkCallback = object : ConnectivityManager.NetworkCallback() {
        override fun onAvailable(network: Network) {
            viewModelScope.launch { session?.retryAfterNetwork() }
        }
    }

    init {
        viewModelScope.launch {
            accounts = accountStore.load(settingsStore::legacyEpgUrl)
            Diagnostics.secrets = secretsOf(accounts)
            val active = accounts.active
            state = if (active == null) AppState.Login() else AppState.Main(open(active))
        }
        connectivity.registerDefaultNetworkCallback(networkCallback)
        viewModelScope.launch {
            settingsStore.settings.collect { Diagnostics.setEnabled(it.diagnostics) }
        }
    }

    override fun onCleared() {
        connectivity.unregisterNetworkCallback(networkCallback)
        session?.close()
    }

    private fun open(account: Account): AccountSession {
        session?.close()
        return AccountSession(application, account, viewModelScope, http, client).also { session = it }
    }

    private suspend fun saveAccounts(list: AccountList) {
        accounts = list
        Diagnostics.secrets = secretsOf(list)
        accountStore.save(list)
    }

    fun startAddAccount() {
        state = AppState.Login(canCancel = session != null)
    }

    fun startEditAccount(id: String) {
        val account = accounts.accounts.firstOrNull { it.id == id } ?: return
        state = AppState.Login(
            name = account.name,
            server = account.server,
            username = account.username,
            password = account.password,
            editingId = account.id,
            canCancel = true,
            hideNewCategories = account.hideNewCategories,
        )
    }

    fun cancelAccountForm() {
        val current = session ?: return
        state = AppState.Main(current, openSettings = true)
    }

    private fun missingMessage(mode: LoginMode) =
        tr(if (mode == LoginMode.M3U) R.string.err_m3u_link else R.string.err_fill_account)

    private fun AppState.Login.with(input: LoginInput) = copy(
        mode = input.mode,
        name = input.name,
        server = input.server,
        username = input.username,
        password = input.password,
        hideNewCategories = input.hideNewCategories,
    )

    private var testJob: Job? = null

    /** Testa a conta sem a guardar: entra, lê a lista de canais e abre um canal. */
    fun testAccount(input: LoginInput) {
        val form = (state as? AppState.Login)?.with(input) ?: return
        val credentials = credentialsFrom(input)
        if (credentials == null) {
            state = form.copy(error = missingMessage(input.mode), test = null)
            return
        }
        testJob?.cancel()
        testJob = viewModelScope.launch {
            fun update(change: (AppState.Login) -> AppState.Login) {
                (state as? AppState.Login)?.let { state = change(it) }
            }
            state = form.copy(error = null, test = null, testing = tr(R.string.progress_validating))
            val preference = settings.value?.format ?: FormatPreference.AUTOMATIC
            val outcome = try {
                val report = ConnectionTest.run(
                    client,
                    credentials,
                    chooseFormat = { StreamPlan.formats(it, preference).first() },
                ) { channels -> update { it.copy(testing = tr(R.string.progress_reading_channels, channels)) } }
                describe(report)
            } catch (e: XtreamException) {
                TestOutcome(ok = false, lines = listOf(e.userMessage()))
            }
            update { it.copy(testing = null, test = outcome) }
        }
    }

    private fun describe(report: ConnectionReport): TestOutcome {
        val account = report.account
        val lines = buildList {
            val expires = account.expiresAtEpochSeconds?.let {
                DateFormat.getDateInstance(DateFormat.MEDIUM).format(Date(it * 1000))
            }
            add(if (expires != null) tr(R.string.test_account_until, expires) else tr(R.string.test_account_ok))
            if (account.maxConnections != null) {
                add(tr(R.string.test_connections, account.activeConnections ?: 0, account.maxConnections))
            }
            add(trPlural(R.plurals.channels_count, report.channels))
            add(
                if (report.streamError == null) {
                    tr(R.string.test_stream_ok, report.streamMs ?: 0)
                } else {
                    tr(R.string.test_stream_failed, report.streamError.userMessage())
                },
            )
        }
        return TestOutcome(ok = report.streamError == null, lines = lines)
    }

    /** Acrescenta uma conta nova ou grava as alterações da que está a ser editada. */
    fun submitAccount(input: LoginInput) {
        val form = (state as? AppState.Login)?.with(input) ?: return
        testJob?.cancel()
        val credentials = credentialsFrom(input)
        if (credentials == null) {
            state = form.copy(error = missingMessage(input.mode), progress = null, testing = null, test = null)
            return
        }
        val duplicate = accounts.accounts.any {
            it.id != form.editingId && it.server == credentials.server && it.username == credentials.username
        }
        // No modo de servidor, o formulário passa a mostrar o endereço já limpo e os campos preenchidos.
        val shown = if (input.mode == LoginMode.M3U) {
            form
        } else {
            form.copy(server = credentials.server, username = credentials.username, password = credentials.password)
        }
        fun formState(error: String? = null, progress: String? = null) =
            shown.copy(error = error, progress = progress, testing = null, test = null)
        if (duplicate) {
            state = formState(error = tr(R.string.err_account_exists))
            return
        }
        val displayName = Accounts.displayName(input.name, credentials.server)
        if (form.editingId == null) {
            addAccount(displayName, credentials, input.hideNewCategories, ::formState)
        } else {
            editAccount(form.editingId, displayName, credentials, input.hideNewCategories, ::formState)
        }
    }

    private fun addAccount(
        name: String,
        credentials: XtreamCredentials,
        hideNewCategories: Boolean,
        formState: (String?, String?) -> AppState.Login,
    ) {
        val id = UUID.randomUUID().toString().replace("-", "").take(ID_LENGTH)
        val account = Account(
            id = id,
            name = name,
            server = credentials.server,
            username = credentials.username,
            password = credentials.password,
            databaseName = Accounts.databaseName(id),
            hideNewCategories = hideNewCategories,
        )
        viewModelScope.launch {
            state = formState(null, tr(R.string.progress_validating))
            // A conta nova tem a sua base de dados. A anterior só fecha se a nova funcionar.
            val candidate = AccountSession(application, account, viewModelScope, http, client)
            try {
                candidate.firstSync { channels -> state = formState(null, tr(R.string.progress_reading_channels, channels)) }
            } catch (e: XtreamException) {
                candidate.close()
                application.deleteDatabase(account.databaseName)
                state = formState(e.userMessage(), null)
                return@launch
            }
            session?.close()
            session = candidate
            saveAccounts(Accounts.upsertAndActivate(accounts, account))
            state = AppState.Main(candidate)
            candidate.startVodSync()
        }
    }

    /** Valida a conta no servidor e grava. Os dados da conta ficam todos. */
    private fun editAccount(
        id: String,
        name: String,
        credentials: XtreamCredentials,
        hideNewCategories: Boolean,
        formState: (String?, String?) -> AppState.Login,
    ) {
        val existing = accounts.accounts.firstOrNull { it.id == id } ?: return
        viewModelScope.launch {
            state = formState(null, tr(R.string.progress_validating))
            try {
                client.login(credentials)
            } catch (e: XtreamException) {
                state = formState(e.userMessage(), null)
                return@launch
            }
            val updated = existing.copy(
                name = name,
                server = credentials.server,
                username = credentials.username,
                password = credentials.password,
                hideNewCategories = hideNewCategories,
            )
            saveAccounts(Accounts.update(accounts, updated))
            val current = session
            if (current != null && current.account.id == id) {
                current.updateAccount(updated)
                current.syncNow()
            }
            state = current?.let { AppState.Main(it, openSettings = true) } ?: AppState.Login()
        }
    }

    fun switchAccount(id: String) {
        if (session?.account?.id == id) return
        val account = accounts.accounts.firstOrNull { it.id == id } ?: return
        viewModelScope.launch {
            saveAccounts(Accounts.activate(accounts, id))
            state = AppState.Main(open(account))
        }
    }

    /** Apaga a conta e todos os dados dela neste aparelho. */
    fun removeAccount(id: String) {
        val account = accounts.accounts.firstOrNull { it.id == id } ?: return
        viewModelScope.launch {
            val wasActive = session?.account?.id == id
            if (wasActive) {
                session?.close()
                session = null
            }
            application.deleteDatabase(account.databaseName)
            val remaining = Accounts.remove(accounts, id)
            saveAccounts(remaining)
            val next = remaining.active
            state = when {
                !wasActive -> session?.let { AppState.Main(it, openSettings = true) } ?: AppState.Login()
                next != null -> AppState.Main(open(next), openSettings = true)
                else -> AppState.Login()
            }
        }
    }

    /** Se as categorias que aparecem pela primeira vez na conta ativa ficam escondidas. */
    val hideNewCategories: Boolean get() = session?.account?.hideNewCategories ?: false

    fun setHideNewCategories(hidden: Boolean) {
        val current = session ?: return
        val updated = current.account.copy(hideNewCategories = hidden)
        current.updateAccount(updated)
        viewModelScope.launch { saveAccounts(Accounts.update(accounts, updated)) }
    }

    fun updateEpgUrl(url: String) {
        val current = session ?: return
        val updated = current.account.copy(epgUrl = url.trim())
        current.updateAccount(updated)
        viewModelScope.launch { saveAccounts(Accounts.update(accounts, updated)) }
    }

    /** O relatório de diagnóstico, com o texto que o utilizador vê e o link que vai no QR. */
    suspend fun diagnosticExport(): DiagnosticExport = withContext(Dispatchers.IO) {
        val current = settings.value ?: PlayerSettings()
        val info = application.packageManager.getPackageInfo(application.packageName, 0)
        val context = ReportContext(
            appVersion = "${info.versionName} (${info.longVersionCode})",
            device = "${Build.MANUFACTURER} ${Build.MODEL}",
            android = "Android ${Build.VERSION.RELEASE} (API ${Build.VERSION.SDK_INT})",
            settings = "lat=${current.latency.name} fmt=${current.format.name} fps=${current.frameRate.name}" +
                " tun=${if (current.tunneling) 1 else 0} fit=${current.videoFit.name} accounts=${accounts.accounts.size}",
        )
        val sessions = Diagnostics.sessions.recent(REPORT_SESSIONS)
        val crashes = Diagnostics.crashes.all()
        val secrets = secretsOf(accounts)
        val title = DiagnosticReport.title(sessions, crashes)
        val body = DiagnosticReport.body(context, sessions, Diagnostics.log.lines(), crashes, secrets, tr(R.string.report_intro))
        DiagnosticExport(body, DiagnosticReport.issueUrl(title, body), DiagnosticReport.mailUrl(title, body))
    }

    private fun secretsOf(list: AccountList): List<String> =
        list.accounts.flatMap { listOf(Accounts.defaultName(it.server), it.username, it.password) }

    private companion object {
        const val ID_LENGTH = 12
        const val REPORT_SESSIONS = 40
    }
}
