import { topCities } from "../query";
import { TopNDataContainer } from "./TopNDataContainer";
import { TopNChart } from "./TopNChart";

type Props = {
  appId: string;
};

export function CityWidget(props: Props) {
  return (
    <TopNDataContainer appId={props.appId} queryName="top-cities" query={topCities}>
      {(data) => (
        <TopNChart
          {...data}
          id="cities"
          title="Cities"
          defaultFormat="percentage"
          valueLabel="Sessions"
        />
      )}
    </TopNDataContainer>
  );
}
