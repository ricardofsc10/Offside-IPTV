package io.github.ricardofsc10.offsideplayer.data.settings

import org.junit.Assert.assertEquals
import org.junit.Test

class StatsModeTest {
    @Test
    fun quemTinhaAsEstatisticasLigadasVeAsAoMudarDeCanal() {
        assertEquals(StatsMode.ON_ZAP, StatsMode.stored(null, legacyOn = true))
        assertEquals(StatsMode.OFF, StatsMode.stored(null, legacyOn = false))
        assertEquals(StatsMode.OFF, StatsMode.stored(null, legacyOn = null))
    }

    @Test
    fun oModoGuardadoGanhaAoInterruptorAntigo() {
        assertEquals(StatsMode.ALWAYS, StatsMode.stored("ALWAYS", legacyOn = true))
        assertEquals(StatsMode.OFF, StatsMode.stored("OFF", legacyOn = true))
    }
}
