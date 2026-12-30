import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Cloud, Cpu, Settings2 } from 'lucide-react'
import { api, type AgentProviderSetting, type Effort, type ModelProvider } from '../api'
import { AgentIcon, Badge, ErrorMessage, Loading, PageHeader, SectionTitle } from '../components'

export function SettingsPage() {
  const queryClient = useQueryClient()
  const providers = useQuery({ queryKey: ['agent-providers'], queryFn: api.agentProviders })
  const refresh = () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: ['agent-providers'] }),
      queryClient.invalidateQueries({ queryKey: ['status'] }),
    ])
  const setProvider = useMutation({
    mutationFn: ({ agent, provider }: { agent: string; provider: ModelProvider }) =>
      api.setAgentProvider(agent, provider),
    onSuccess: refresh,
  })
  const setEffort = useMutation({
    mutationFn: ({ agent, effort }: { agent: string; effort: Effort }) => api.setAgentEffort(agent, effort),
    onSuccess: refresh,
  })

  return (
    <section className="page narrow">
      <div>
        <PageHeader icon={Settings2} title="Settings" />
        <SectionTitle icon={Cpu}>Agent models</SectionTitle>
        <p className="page-description">
          Which model each agent runs on, and how much effort Anthropic's model spends on an answer. A change applies
          from the agent's next request and is kept across restarts; choosing the default again follows the deployment's
          setting.
        </p>

        {setProvider.isError && <ErrorMessage error={setProvider.error} />}
        {setEffort.isError && <ErrorMessage error={setEffort.error} />}
        {providers.isPending && <Loading what="the agents' providers" />}
        {providers.isError && <ErrorMessage error={providers.error} />}
        {providers.data && (
          <ul className="agent-providers">
            {providers.data.map((setting) => (
              <AgentProviderItem
                key={setting.agent}
                setting={setting}
                busy={
                  (setProvider.isPending && setProvider.variables?.agent === setting.agent) ||
                  (setEffort.isPending && setEffort.variables?.agent === setting.agent)
                }
                onChoose={(provider) => setProvider.mutate({ agent: setting.agent, provider })}
                onChooseEffort={(effort) => setEffort.mutate({ agent: setting.agent, effort })}
              />
            ))}
          </ul>
        )}
      </div>
    </section>
  )
}

const effortLabels: Record<NonNullable<Effort>, string> = {
  Low: 'Low',
  Medium: 'Medium',
  High: 'High',
  Xhigh: 'Extra high',
  Max: 'Max',
}

function AgentProviderItem({
  setting,
  busy,
  onChoose,
  onChooseEffort,
}: {
  setting: AgentProviderSetting
  busy: boolean
  onChoose: (provider: ModelProvider) => void
  onChooseEffort: (effort: Effort) => void
}) {
  const current = setting.choices.find((choice) => choice.provider === setting.provider)

  return (
    <li className="card provider">
      <AgentIcon agent={setting.agent} />
      <div className="provider-name">
        <strong>
          {setting.agent}
          {setting.provider !== setting.defaultProvider && (
            <Badge tone="pending">default {providerLabel(setting.defaultProvider)}</Badge>
          )}
        </strong>
        {current?.model && <code>{current.model}</code>}
      </div>
      <div className="segmented" role="group" aria-label={`${setting.agent}'s provider`}>
        {setting.choices.map((choice) => (
          <button
            key={choice.provider}
            aria-pressed={choice.provider === setting.provider}
            disabled={busy || choice.provider === setting.provider || choice.unavailable !== null}
            title={choice.unavailable ?? choice.model}
            onClick={() => onChoose(choice.provider)}
          >
            {choice.provider === 'OpenAICompatible' ? <Cpu aria-hidden /> : <Cloud aria-hidden />}
            {providerLabel(choice.provider)}
          </button>
        ))}
      </div>
      {setting.provider === 'Anthropic' && (
        <label className="provider-effort">
          Effort
          <select
            aria-label={`${setting.agent}'s effort`}
            value={setting.effort ?? ''}
            disabled={busy}
            onChange={(event) => onChooseEffort((event.target.value || null) as Effort)}
          >
            {/* Without a configured effort, the default is to send none and leave it to the model. */}
            {setting.defaultEffort === null && <option value="">Model's own (default)</option>}
            {Object.entries(effortLabels).map(([effort, label]) => (
              <option key={effort} value={effort}>
                {effort === setting.defaultEffort ? `${label} (default)` : label}
              </option>
            ))}
          </select>
        </label>
      )}
    </li>
  )
}

function providerLabel(provider: ModelProvider) {
  return provider === 'OpenAICompatible' ? 'Local model' : 'Anthropic'
}
