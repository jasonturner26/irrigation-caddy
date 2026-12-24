import { api, type ControllerOptions } from '../api'
import { refresh, useAction, useLive } from '../data'
import { ErrorNote, Switch } from '../ui'

/** Wiring settings that live in the controller itself, so its own page shows the same. */
export function ControllerOptionsForm() {
  const options = useLive().data?.health.options
  const { busy, error, run } = useAction()
  if (!options) return <p className="text-soft">Shown once the controller has answered.</p>
  const change = (name: string, edit: Partial<ControllerOptions>) =>
    run(name, async () => { await api.put('/controller/options', { ...options, ...edit }); await refresh('live') })
  return (
    <div className="space-y-4">
      <Switch label="Master valve" hint="Output 10 opens together with every zone. Turn this on only if a master valve or pump relay is wired to it."
        on={options.masterValve} busy={busy === 'master'} disabled={!!busy} onChange={(masterValve) => change('master', { masterValve })} />
      <Switch label="Rain sensor" hint="The controller won't water while the sensor is wet."
        on={options.rainSensor} busy={busy === 'rain'} disabled={!!busy} onChange={(rainSensor) => change('rain', { rainSensor })} />
      {options.rainSensor && (
        <Switch label="Sensor is normally open" hint="Turn this around if the app says wet while the sensor is dry."
          on={options.rainSensorNormallyOpen} busy={busy === 'open'} disabled={!!busy} onChange={(rainSensorNormallyOpen) => change('open', { rainSensorNormallyOpen })} />
      )}
      <ErrorNote>{error}</ErrorNote>
    </div>
  )
}
