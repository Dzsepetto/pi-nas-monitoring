import { useTranslation } from 'react-i18next'
import Topbar from '../components/elements/TopBar/Topbar'
import ServiceStatusListWidget from '../components/widgets/service/Status/ServiceStatusListWidget'
import ServiceStatusTileWidget from '../components/widgets/service/Tile/ServiceStatusTileWidget'
import './style/servicesPage.css'

function ServicesPage() {
  const {t} = useTranslation()
  return (
    <>
      <Topbar
        title={t('service.title')}
        subtitle={t('service.sub-title')}
      />

      <section className="services-widgets">
        <ServiceStatusListWidget />
        <ServiceStatusTileWidget />
      </section>
    </>
  )
}

export default ServicesPage