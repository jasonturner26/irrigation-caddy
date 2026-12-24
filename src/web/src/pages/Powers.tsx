import { Switch } from '../ui'

export interface PowerChoice { mayWater: boolean; mayChange: boolean }

export function Powers({ value, onChange }: { value: PowerChoice; onChange: (value: PowerChoice) => void }) {
  return (
    <div className="space-y-3">
      <Switch label="See the garden" hint="Zones, programs, weather and history" on disabled onChange={() => {}} />
      <Switch label="Water" hint="Start, stop, skip and pause watering" on={value.mayWater} onChange={(mayWater) => onChange({ ...value, mayWater })} />
      <Switch label="Change settings" hint="Zones, programs and watering rules" on={value.mayChange} onChange={(mayChange) => onChange({ ...value, mayChange })} />
    </div>
  )
}
