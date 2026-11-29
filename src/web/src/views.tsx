import type { ReactNode } from 'react'
import {
  Accordion,
  AccordionHeader,
  AccordionItem,
  AccordionPanel,
  Badge,
  Card,
  MessageBar,
  MessageBarBody,
  Table,
  TableBody,
  TableCell,
  TableHeader,
  TableHeaderCell,
  TableRow,
  Text,
  makeStyles,
  tokens,
} from '@fluentui/react-components'
import type { BadgeProps } from '@fluentui/react-components'
import type { Debate, Items, Order, Section } from './telemetry'

export type BadgeColor = NonNullable<BadgeProps['color']>

export const number = new Intl.NumberFormat('en-US', { maximumFractionDigits: 4 })
export const price = new Intl.NumberFormat('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 4 })
const date = new Intl.DateTimeFormat('en-GB', {
  day: '2-digit', month: 'short', hour: '2-digit', minute: '2-digit', timeZone: 'UTC',
})

export function readableStatus(value: string) {
  return value.replaceAll('_', ' ').toLowerCase().replace(/^./, ch => ch.toUpperCase())
}

export function formatTradingStateLabel(state: string | null) {
  switch (state) {
    case 'ACTIVE': return 'Active'
    case 'HALTED_MANUAL': return 'Halted Manual'
    case 'HALTED_DAILY_LOSS': return 'Halted Daily Loss'
    case 'HALTED_SYSTEM_ERROR': return 'Halted System Error'
    default: return 'Unavailable'
  }
}

export function orderStatusColor(status: string): BadgeColor {
  const normalized = status.toUpperCase()
  if (normalized.startsWith('REJECTED') || normalized.startsWith('FAILED')) return 'danger'
  if (normalized === 'PENDING_SUBMIT' || normalized === 'DUPLICATE') return 'warning'
  if (
    normalized === 'SUBMITTED' || normalized === 'NEW' || normalized === 'ACCEPTED' ||
    normalized === 'PARTIALLY_FILLED' || normalized === 'FILLED'
  ) return 'success'
  return 'subtle'
}

export const useViewStyles = makeStyles({
  stack: { display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalL, minWidth: 0 },
  sectionHeading: {
    display: 'flex', flexWrap: 'wrap', alignItems: 'baseline', justifyContent: 'space-between',
    gap: tokens.spacingHorizontalM,
  },
  heading: {
    margin: 0, fontSize: tokens.fontSizeBase400, fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForeground1,
  },
  muted: { color: tokens.colorNeutralForeground3 },
  grid: {
    display: 'grid', gap: tokens.spacingHorizontalM,
    gridTemplateColumns: 'repeat(auto-fit, minmax(min(11rem, 100%), 1fr))',
  },
  card: {
    backgroundColor: tokens.colorNeutralBackground2,
    border: `1px solid ${tokens.colorNeutralStroke2}`,
    borderRadius: tokens.borderRadiusMedium,
  },
  kpiValue: {
    fontSize: tokens.fontSizeHero700, lineHeight: tokens.lineHeightHero700,
    fontWeight: tokens.fontWeightSemibold, fontVariantNumeric: 'tabular-nums',
  },
  operator: { display: 'flex', flexWrap: 'wrap', alignItems: 'center', gap: tokens.spacingHorizontalM },
  danger: {
    backgroundColor: tokens.colorStatusDangerBackground3,
    color: tokens.colorNeutralForegroundOnBrand,
    ':hover': { backgroundColor: tokens.colorStatusDangerForeground3, color: tokens.colorNeutralForegroundOnBrand },
  },
  warning: {
    backgroundColor: tokens.colorStatusWarningBackground3,
    color: tokens.colorNeutralForeground1,
    ':hover': { backgroundColor: tokens.colorStatusWarningForeground3, color: tokens.colorNeutralForegroundOnBrand },
  },
  scroll: {
    overflowX: 'auto',
    border: `1px solid ${tokens.colorNeutralStroke2}`,
    borderRadius: tokens.borderRadiusMedium,
    backgroundColor: tokens.colorNeutralBackground2,
  },
  table: { minWidth: '40rem', fontVariantNumeric: 'tabular-nums' },
  nowrap: { whiteSpace: 'nowrap' },
  mono: { fontFamily: tokens.fontFamilyMonospace, fontSize: tokens.fontSizeBase200 },
  twoCol: {
    display: 'grid', gap: tokens.spacingVerticalL,
    gridTemplateColumns: 'repeat(auto-fit, minmax(min(31rem, 100%), 1fr))',
  },
  debateTitle: { display: 'flex', flexDirection: 'column', gap: '2px', minWidth: 0, overflowWrap: 'anywhere' },
  debateBody: {
    display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalM, paddingBottom: tokens.spacingVerticalM,
  },
  parallel: {
    display: 'grid', gap: tokens.spacingHorizontalM,
    gridTemplateColumns: 'repeat(auto-fit, minmax(min(13rem, 100%), 1fr))',
  },
  stage: {
    minWidth: 0, padding: tokens.spacingHorizontalM,
    backgroundColor: tokens.colorNeutralBackground3, borderRadius: tokens.borderRadiusMedium,
    border: `1px solid ${tokens.colorNeutralStroke2}`,
  },
  pre: {
    margin: `${tokens.spacingVerticalXS} 0 0`, whiteSpace: 'pre-wrap', overflowWrap: 'anywhere',
    fontFamily: tokens.fontFamilyMonospace, fontSize: tokens.fontSizeBase200,
  },
  list: { margin: 0, paddingLeft: tokens.spacingHorizontalXL, overflowWrap: 'anywhere' },
})

export function Heading({ id, children, aside }: { id: string; children: ReactNode; aside?: ReactNode }) {
  const styles = useViewStyles()
  return (
    <div className={styles.sectionHeading}>
      <h2 id={id} className={styles.heading}>{children}</h2>
      {aside}
    </div>
  )
}

export function UtcTime({ value }: { value: string }) {
  const timestamp = new Date(value)
  return Number.isNaN(timestamp.getTime()) ? <>Unknown</> : (
    <time dateTime={value}>{date.format(timestamp)} UTC</time>
  )
}

export function DataList<T>({
  section, empty, children,
}: {
  section: Section<Items<T>> | undefined
  empty: string
  children: (items: T[]) => ReactNode
}) {
  const styles = useViewStyles()
  const note = (text: string) => <Card className={styles.card}><Text className={styles.muted}>{text}</Text></Card>
  if (!section) return note('Loading telemetry…')
  if (section.state !== 'ready') {
    return note(section.state === 'offline' ? 'Telemetry is temporarily offline.' : 'This host does not expose this telemetry.')
  }
  if (section.value.databaseConfigured === false) return note('PostgreSQL is not configured.')
  const { items, dropped } = section.value
  return (
    <>
      {dropped > 0 && (
        <MessageBar intent="warning">
          <MessageBarBody>{dropped} invalid {dropped === 1 ? 'row skipped' : 'rows skipped'}.</MessageBarBody>
        </MessageBar>
      )}
      {items.length === 0 ? note(dropped > 0 ? 'No valid rows received.' : empty) : children(items)}
    </>
  )
}

export function DataTable({ label, columns, children }: { label: string; columns: string[]; children: ReactNode }) {
  const styles = useViewStyles()
  return (
    <div className={styles.scroll} tabIndex={0} role="region" aria-label={label}>
      <Table className={styles.table} aria-label={label} size="small">
        <TableHeader>
          <TableRow>{columns.map(column => <TableHeaderCell key={column}>{column}</TableHeaderCell>)}</TableRow>
        </TableHeader>
        <TableBody>{children}</TableBody>
      </Table>
    </div>
  )
}

function Stage({ name, data }: { name: string; data: unknown }) {
  const styles = useViewStyles()
  return (
    <div className={styles.stage}>
      <Text as="h3" weight="semibold" size={300} block>{name}</Text>
      {data == null ? <Text className={styles.muted} block>No result recorded.</Text> : (
        <pre className={styles.pre}>{typeof data === 'string' ? data : JSON.stringify(data, null, 2)}</pre>
      )}
    </div>
  )
}

function DebateItem({ debate }: { debate: Debate }) {
  const styles = useViewStyles()
  const risk = debate.riskEvaluation
  return (
    <AccordionItem value={debate.proposalId}>
      <AccordionHeader expandIconPosition="start">
        <span className={styles.debateTitle}>
          <Text weight="semibold">{debate.headline}</Text>
          <Text size={200} className={styles.muted}>{debate.source} · <UtcTime value={debate.publishedAtUtc} /></Text>
        </span>
        <Badge appearance="outline" color="informative" shape="rounded" className={styles.nowrap}>
          {debate.ticker ? debate.ticker + ' · ' : ''}{readableStatus(debate.finalAction)}
        </Badge>
      </AccordionHeader>
      <AccordionPanel>
        <div className={styles.debateBody}>
          <Stage name="FactAnalyst" data={debate.fact} />
          <div className={styles.parallel} role="group" aria-label="Parallel agents">
            <Stage name="BullAgent" data={debate.bull} />
            <Stage name="BearAgent" data={debate.bear} />
            <Stage name="SoftRiskAgent" data={debate.softRisk} />
          </div>
          <Stage name="JudgeAgent" data={debate.judge} />
          <div className={styles.stage}>
            <Text as="h3" weight="semibold" size={300} block>HardRiskManager · Verdict</Text>
            {risk ? (
              <>
                <Text block>{risk.approved ? 'Risk approved' : 'Risk rejected'}{risk.tradingState ? ' · ' + readableStatus(risk.tradingState) : ''}</Text>
                {risk.rejectionReason && <Text block>{risk.rejectionReason}</Text>}
                {risk.calculatedQty != null && <Text block>Calculated quantity {number.format(risk.calculatedQty)}</Text>}
                {Array.isArray(risk.violations) && risk.violations.length > 0 ? (
                  <ul className={styles.list}>{risk.violations.map((violation: unknown, index) => (
                    <li key={index}>{typeof violation === 'string' ? violation : JSON.stringify(violation)}</li>
                  ))}</ul>
                ) : <Text className={styles.muted} block>No violations reported.</Text>}
              </>
            ) : <Text className={styles.muted} block>No verdict recorded.</Text>}
          </div>
        </div>
      </AccordionPanel>
    </AccordionItem>
  )
}

export function DebateList({ items }: { items: Debate[] }) {
  const styles = useViewStyles()
  return (
    <Card className={styles.card}>
      <Accordion multiple collapsible>{items.map(debate => <DebateItem key={debate.proposalId} debate={debate} />)}</Accordion>
    </Card>
  )
}

export function OrdersTable({ items }: { items: Order[] }) {
  const styles = useViewStyles()
  return (
    <DataTable
      label="Paper orders audit"
      columns={['Symbol', 'Side', 'Qty', 'Limit', 'Stop Loss', 'Take Profit', 'Status', 'Client Order ID', 'Updated']}
    >
      {items.map(order => (
        <TableRow key={order.clientOrderId}>
          <TableCell><Text weight="semibold">{order.symbol}</Text></TableCell>
          <TableCell>{order.side}</TableCell>
          <TableCell>{number.format(order.qty)}</TableCell>
          <TableCell>{order.limitPrice == null ? '—' : price.format(order.limitPrice)}</TableCell>
          <TableCell>{order.stopLossPrice == null ? '—' : price.format(order.stopLossPrice)}</TableCell>
          <TableCell>{order.takeProfitPrice == null ? '—' : price.format(order.takeProfitPrice)}</TableCell>
          <TableCell>
            <Badge appearance="tint" color={orderStatusColor(order.status)} shape="rounded">{readableStatus(order.status)}</Badge>
          </TableCell>
          <TableCell className={styles.nowrap}><code className={styles.mono}>{order.clientOrderId}</code></TableCell>
          <TableCell className={styles.nowrap}><UtcTime value={order.updatedAtUtc} /></TableCell>
        </TableRow>
      ))}
    </DataTable>
  )
}
