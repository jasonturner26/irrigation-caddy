import { Choice, Select } from '../ui'
import type { Settings } from '../api'

type Preferences = Pick<Settings, 'units' | 'clockFormat' | 'timeZone'>

export function PreferenceFields({ value, onChange }: { value: Preferences; onChange: (change: Partial<Preferences>) => void }) {
  const zones = Intl.supportedValuesOf('timeZone')
  if (!zones.includes(value.timeZone)) zones.unshift(value.timeZone)
  return (
    <>
      <Choice
        label="Units"
        value={value.units}
        options={[{ value: 'Metric', label: 'Metric (mm, °C)' }, { value: 'Imperial', label: 'Imperial (in, °F)' }]}
        onPick={(units) => onChange({ units })}
      />
      <Choice
        label="Clock"
        value={value.clockFormat}
        options={[{ value: 'Hours24', label: '18:30' }, { value: 'Hours12', label: '6:30 PM' }]}
        onPick={(clockFormat) => onChange({ clockFormat })}
      />
      <Select
        label="Time zone of the garden"
        value={value.timeZone}
        options={zones.map((z) => ({ value: z, label: z.replaceAll('_', ' ') }))}
        onPick={(timeZone) => onChange({ timeZone })}
      />
    </>
  )
}
