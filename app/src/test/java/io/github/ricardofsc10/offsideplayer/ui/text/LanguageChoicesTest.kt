package io.github.ricardofsc10.offsideplayer.ui.text

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class LanguageChoicesTest {
    private val available = listOf("en", "ar", "pt-PT")

    @Test
    fun linguasVemDasPastasComPortuguesDePortugal() {
        assertEquals(available, LanguageChoices.fromFolders("en,ar,pt"))
        assertEquals(listOf("en", "pt-BR"), LanguageChoices.fromFolders("en,pt-BR"))
    }

    @Test
    fun escolhaDasVersoesAntigasContinua() {
        assertEquals("pt-PT", LanguageChoices.stored("PORTUGUESE", available))
        assertEquals("en", LanguageChoices.stored("ENGLISH", available))
        assertNull(LanguageChoices.stored("AUTOMATIC", available))
        assertNull(LanguageChoices.stored(null, available))
    }

    @Test
    fun linguaQueDeixouDeExistirVoltaAAutomatica() {
        assertEquals("ar", LanguageChoices.stored("ar", available))
        assertNull(LanguageChoices.stored("fr", available))
    }

    @Test
    fun setasPercorremAsLinguasNosDoisSentidos() {
        assertEquals("en", LanguageChoices.step(null, available))
        assertEquals("ar", LanguageChoices.step("en", available))
        assertEquals("pt-PT", LanguageChoices.step("ar", available))
        assertNull(LanguageChoices.step("pt-PT", available))
        assertEquals("pt-PT", LanguageChoices.step(null, available, forward = false))
        assertEquals("en", LanguageChoices.step("ar", available, forward = false))
    }

    @Test
    fun nomeDaLinguaNelaPropria() {
        assertEquals("English", LanguageChoices.nativeName("en"))
        assertEquals("Português", LanguageChoices.nativeName("pt-PT"))
        assertEquals("العربية", LanguageChoices.nativeName("ar"))
    }
}
